using System.Globalization;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Analysis;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Analysis;

/// <summary>
/// Analyzes grain and column cardinality for Power BI tables.
/// </summary>
public class GrainAnalysisService
{
    private const double LowCardinalityThreshold = 0.1;
    private const int HighCardinalityRowThreshold = 1000;
    private const int CoarseGrainRatioThreshold = 5;

    private readonly DaxQueryService _daxService;
    private readonly DmvQueryService _dmvService;
    private readonly ITableClassificationService _classificationService;
    private readonly TomConnectionManager _connectionManager;
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public GrainAnalysisService(
        DaxQueryService daxService,
        DmvQueryService dmvService,
        ITableClassificationService classificationService,
        TomConnectionManager connectionManager,
        TomMetadataProvider metadataProvider,
        FileLogger? logger = null)
    {
        _daxService = daxService ?? throw new ArgumentNullException(nameof(daxService));
        _dmvService = dmvService ?? throw new ArgumentNullException(nameof(dmvService));
        _classificationService = classificationService ?? throw new ArgumentNullException(nameof(classificationService));
        _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));
        _logger = logger;
    }

    /// <summary>
    /// Analyze grain for all tables (or a specific table).
    /// </summary>
    public virtual async Task<GrainAnalysisResult> AnalyzeAsync(
        string? tableName = null,
        CancellationToken cancellationToken = default)
    {
        var metadata = _metadataProvider.GetModelMetadata();
        var tables = metadata.Tables;

        if (!string.IsNullOrWhiteSpace(tableName))
        {
            tables = tables
                .Where(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (tables.Count == 0)
                throw new InvalidOperationException($"Table '{tableName}' not found in model.");
        }

        var storageInfo = await _dmvService.GetTableStorageInfoAsync(cancellationToken);
        var rowCounts = storageInfo.ToDictionary(t => t.TableName, t => t.RowCount, StringComparer.OrdinalIgnoreCase);

        var classifications = await GetTableClassificationsAsync(cancellationToken);
        var relationships = metadata.Relationships;

        var tableProfiles = new List<TableGrainProfile>();
        var issues = new List<GrainIssue>();

        foreach (var table in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!rowCounts.TryGetValue(table.Name, out var rowCount))
                throw new InvalidOperationException($"Row count not found for table '{table.Name}'.");

            if (table.Columns.Count == 0)
                throw new InvalidOperationException($"Table '{table.Name}' has no columns to analyze.");

            var columnNames = table.Columns.Select(c => c.Name).ToList();
            var cardinalityResult = await _daxService.GetTableCardinalityAsync(table.Name, columnNames, cancellationToken);

            var columnCardinalities = BuildColumnCardinalities(
                table,
                rowCount,
                cardinalityResult.ColumnDistinctCounts,
                relationships);

            var grainSummary = BuildGrainSummary(columnCardinalities);

            var currentClassification = classifications.TryGetValue(table.Name, out var classification)
                ? classification
                : "Unknown";
            var suggestedClassification = SuggestClassification(currentClassification, table, rowCount, grainSummary, relationships);

            var profile = new TableGrainProfile
            {
                TableName = table.Name,
                RowCount = rowCount,
                ColumnCount = table.Columns.Count,
                Columns = columnCardinalities,
                Grain = grainSummary,
                CurrentClassification = currentClassification,
                SuggestedClassification = suggestedClassification
            };

            tableProfiles.Add(profile);

            if (IsHighCardinalityDimension(currentClassification, grainSummary, rowCount))
            {
                issues.Add(new GrainIssue
                {
                    TableName = table.Name,
                    IssueType = "HIGH_CARDINALITY_DIMENSION",
                    Description = $"Table classified as Dimension has {rowCount:N0} rows with 100% unique grain columns.",
                    Suggestion = $"Reclassify as {suggestedClassification} table - this data is transactional, not a lookup dimension.",
                    CurrentClassification = currentClassification,
                    SuggestedClassification = suggestedClassification
                });
            }
        }

        var optimizations = DetectCoarseGrainShortcuts(tableProfiles, relationships, rowCounts);

        return new GrainAnalysisResult
        {
            Success = true,
            TotalTables = tableProfiles.Count,
            TablesWithIssues = issues.Count,
            Tables = tableProfiles,
            Issues = issues,
            Optimizations = optimizations
        };
    }

    private async Task<Dictionary<string, string>> GetTableClassificationsAsync(CancellationToken cancellationToken)
    {
        var model = GetModel();
        var classifications = await _classificationService.ClassifyTablesAsync(model, cancellationToken);

        return classifications.ToDictionary(c => c.TableName, c => c.Category.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    protected virtual Model GetModel()
    {
        var server = _connectionManager.GetServer();
        var db = server.Databases.Cast<Database>().FirstOrDefault();
        if (db?.Model == null)
            throw new InvalidOperationException("No database or model found.");

        return db.Model;
    }

    private static List<ColumnCardinality> BuildColumnCardinalities(
        TableMetadata table,
        long rowCount,
        IReadOnlyDictionary<string, long> distinctCounts,
        IReadOnlyList<RelationshipMetadata> relationships)
    {
        var foreignKeyColumns = new HashSet<string>(
            relationships
                .Where(r => string.Equals(r.FromTable, table.Name, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.FromColumn ?? string.Empty)
                .Where(c => !string.IsNullOrWhiteSpace(c)),
            StringComparer.OrdinalIgnoreCase);

        var columns = new List<ColumnCardinality>();

        foreach (var column in table.Columns)
        {
            if (!distinctCounts.TryGetValue(column.Name, out var distinctCount))
                throw new InvalidOperationException($"Distinct count missing for column '{table.Name}.{column.Name}'.");

            var cardinalityRatio = rowCount > 0 ? distinctCount / (double)rowCount : 0;
            var isUnique = rowCount > 0 && distinctCount == rowCount;
            var isForeignKey = foreignKeyColumns.Contains(column.Name);

            columns.Add(new ColumnCardinality
            {
                ColumnName = column.Name,
                DistinctCount = distinctCount,
                CardinalityRatio = cardinalityRatio,
                CardinalityPercent = cardinalityRatio.ToString("P4", CultureInfo.InvariantCulture),
                IsUniqueKey = isUnique,
                IsForeignKey = isForeignKey,
                GrainRole = DetermineGrainRole(column, isUnique, isForeignKey, distinctCount)
            });
        }

        var ordered = columns
            .OrderByDescending(c => c.DistinctCount)
            .ThenBy(c => c.ColumnName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].Rank = i + 1;
        }

        return ordered;
    }

    private static string DetermineGrainRole(ColumnMetadata column, bool isUnique, bool isForeignKey, long distinctCount)
    {
        if (isUnique && column.IsKey)
            return "PrimaryKey";
        if (isUnique)
            return "NaturalKey";
        if (isForeignKey)
            return "ForeignKey";
        if (distinctCount == 0)
            return "Constant";
        return "Attribute";
    }

    private static GrainSummary BuildGrainSummary(IReadOnlyList<ColumnCardinality> columns)
    {
        var grainColumns = columns
            .Where(c => c.IsUniqueKey)
            .Select(c => c.ColumnName)
            .ToList();

        var maxCardinality = columns.Count > 0 ? columns.Max(c => c.CardinalityRatio) : 0;
        var slicerCandidates = columns
            .Where(c => c.CardinalityRatio > 0 && c.CardinalityRatio < LowCardinalityThreshold)
            .Select(c => c.ColumnName)
            .ToList();

        return new GrainSummary
        {
            GrainColumns = grainColumns,
            MaxCardinality = maxCardinality,
            HasUniqueGrain = grainColumns.Count > 0,
            SlicerCandidates = slicerCandidates
        };
    }

    private static bool IsHighCardinalityDimension(string currentClassification, GrainSummary grain, long rowCount)
    {
        return string.Equals(currentClassification, "Dimension", StringComparison.OrdinalIgnoreCase)
               && grain.HasUniqueGrain
               && rowCount >= HighCardinalityRowThreshold;
    }

    private static string SuggestClassification(
        string currentClassification,
        TableMetadata table,
        long rowCount,
        GrainSummary grain,
        IReadOnlyList<RelationshipMetadata> relationships)
    {
        if (!string.Equals(currentClassification, "Dimension", StringComparison.OrdinalIgnoreCase))
            return currentClassification;

        if (!grain.HasUniqueGrain || rowCount < HighCardinalityRowThreshold)
            return currentClassification;

        var outgoing = relationships.Count(r => string.Equals(r.FromTable, table.Name, StringComparison.OrdinalIgnoreCase));
        var incoming = relationships.Count(r => string.Equals(r.ToTable, table.Name, StringComparison.OrdinalIgnoreCase));

        if (outgoing > 0 && incoming > 0 && table.Columns.Count <= 5)
            return "Bridge";

        return "Fact";
    }

    private static List<GrainOptimization> DetectCoarseGrainShortcuts(
        IReadOnlyList<TableGrainProfile> tables,
        IReadOnlyList<RelationshipMetadata> relationships,
        IReadOnlyDictionary<string, long> rowCounts)
    {
        var profiles = tables.ToDictionary(t => t.TableName, StringComparer.OrdinalIgnoreCase);
        var optimizations = new List<GrainOptimization>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rel in relationships)
        {
            if (string.IsNullOrWhiteSpace(rel.FromTable) || string.IsNullOrWhiteSpace(rel.ToTable))
                continue;

            if (!profiles.TryGetValue(rel.FromTable!, out var factProfile))
                continue;

            var midTable = rel.ToTable!;
            if (!profiles.TryGetValue(midTable, out _))
                continue;

            var factColumn = rel.FromColumn;
            if (string.IsNullOrWhiteSpace(factColumn))
                continue;

            var factColumnCard = factProfile.Columns
                .FirstOrDefault(c => string.Equals(c.ColumnName, factColumn, StringComparison.OrdinalIgnoreCase));
            if (factColumnCard == null || factColumnCard.DistinctCount <= 0)
                continue;

            foreach (var rel2 in relationships.Where(r => string.Equals(r.FromTable, midTable, StringComparison.OrdinalIgnoreCase)))
            {
                if (string.IsNullOrWhiteSpace(rel2.ToTable))
                    continue;

                var dimTable = rel2.ToTable!;
                if (!profiles.TryGetValue(dimTable, out _))
                    continue;

                if (!rowCounts.TryGetValue(midTable, out var midRowCount) || !rowCounts.TryGetValue(dimTable, out var dimRowCount))
                    continue;

                if (dimRowCount <= 0 || midRowCount <= 0)
                    continue;

                if (dimRowCount >= midRowCount)
                    continue;

                if (factColumnCard.DistinctCount > dimRowCount)
                    continue;

                if (midRowCount < dimRowCount * CoarseGrainRatioThreshold)
                    continue;

                var key = $"{factProfile.TableName}|{factColumn}|{dimTable}";
                if (!seen.Add(key))
                    continue;

                var ratio = Math.Round(midRowCount / (double)dimRowCount, 1);
                var improvement = ratio >= 10 ? "High" : ratio >= 5 ? "Medium" : "Low";

                optimizations.Add(new GrainOptimization
                {
                    Type = "COARSE_GRAIN_SHORTCUT",
                    FactTable = factProfile.TableName,
                    FactColumn = factColumn,
                    FactColumnCardinality = factColumnCard.DistinctCount,
                    CurrentPath = new List<string>
                    {
                        $"{midTable} ({midRowCount:N0})",
                        $"{dimTable} ({dimRowCount:N0})"
                    },
                    SuggestedTarget = dimTable,
                    SuggestedTargetCardinality = dimRowCount,
                    RowReduction = $"{midRowCount:N0} -> {dimRowCount:N0} ({ratio}x smaller)",
                    Suggestion = $"Create a surrogate key on {dimTable} and link {factProfile.TableName} directly to it, bypassing {midTable}.",
                    EstimatedImpact = new OptimizationImpact
                    {
                        MemorySavings = $"{ratio}x fewer rows on dimension path",
                        QuerySpeedImprovement = improvement
                    }
                });
            }
        }

        return optimizations;
    }
}
