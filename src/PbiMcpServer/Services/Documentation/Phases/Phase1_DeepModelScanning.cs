using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Analyzers;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation.Metadata;
using PbiMcpServer.Services.Documentation.Metadata;
using PbiMcpServer.Services.AI;
using PbiMcpServer.Services.Documentation.Validation;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 1: Deep Model Scanning
/// Extracts comprehensive metadata from the model
/// </summary>
public class Phase1_DeepModelScanning : IAnalysisPhase
{
    private readonly ITableAnalyzer _tableAnalyzer;
    private readonly IRelationshipAnalyzer _relationshipAnalyzer;
    private readonly BusinessProcessAnalyzer _businessProcessAnalyzer;
    private readonly IClaudeSamplingService _ai;
    private readonly IContextIdentityValidator _identityValidator;
    private readonly IDescriptionGenerationService _descriptionGenerationService;
    private readonly ILogger<Phase1_DeepModelScanning>? _logger;

    public string PhaseName => "Deep Model Scanning";
    public int PhaseNumber => 1;

    public Phase1_DeepModelScanning(
        ITableAnalyzer tableAnalyzer,
        IRelationshipAnalyzer relationshipAnalyzer,
        IClaudeSamplingService ai,
        IContextIdentityValidator identityValidator,
        IDescriptionGenerationService descriptionGenerationService,
        ILogger<Phase1_DeepModelScanning>? logger = null)
    {
        _tableAnalyzer = tableAnalyzer;
        _relationshipAnalyzer = relationshipAnalyzer;
        _businessProcessAnalyzer = new BusinessProcessAnalyzer(null); // Logger type mismatch - using null
        _ai = ai;
        _identityValidator = identityValidator;
        _descriptionGenerationService = descriptionGenerationService;
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(
        AnalysisContext context,
        CancellationToken cancellationToken = default)
    {
        var result = new PhaseResult
        {
            PhaseName = PhaseName,
            PhaseNumber = PhaseNumber
        };

        try
        {
            _logger?.LogInformation("Phase 1: Deep Model Scanning started");

            // PHASE 1 REFACTOR: AI sampling removed - pure data extraction only
            // AI analysis will be done in Phase 2 (future implementation)
            
            // Analyze all tables - ensure we get ALL tables from model
            var modelTableCount = context.Model.Tables.Count;
            _logger?.LogInformation("Phase 1: Model contains {ModelTableCount} tables - extracting all", modelTableCount);
            
            var tables = await _tableAnalyzer.AnalyzeTablesAsync(context.Model, cancellationToken);

            // Validate we extracted all tables
            if (tables.Count != modelTableCount)
            {
                _logger?.LogWarning("Phase 1: Table count mismatch! Model has {ModelCount} tables but analyzer returned {AnalyzedCount} tables",
                    modelTableCount, tables.Count);
                
                // Log missing tables
                var analyzedTableNames = tables.Select(t => t.TableName).ToHashSet();
                var missingTables = context.Model.Tables.Cast<Table>()
                    .Where(t => !analyzedTableNames.Contains(t.Name))
                    .Select(t => t.Name)
                    .ToList();
                
                if (missingTables.Any())
                {
                    _logger?.LogWarning("Phase 1: Missing tables: {MissingTables}", string.Join(", ", missingTables));
                }
            }
            else
            {
                _logger?.LogInformation("Phase 1: Successfully extracted all {TableCount} tables from model", tables.Count);
            }
            
            // Detect business process flow
            _logger?.LogInformation("Detecting business process flow from {TableCount} tables", tables.Count);
            var processFlow = _businessProcessAnalyzer.DetectProcessFlow(tables);
            context.SetData("processFlow", processFlow);
            _logger?.LogInformation("Process flow detected: {ProcessName} with {StepCount} steps",
                processFlow.ProcessName, processFlow.Steps.Count);
            
            // Enrich table analysis with process flow context
            if (_tableAnalyzer is TableAnalyzer tableAnalyzer)
            {
                _logger?.LogInformation("Enriching table analysis with process flow context");
                tableAnalyzer.EnrichWithProcessFlow(tables, processFlow);
            }
            
            context.SetData("tables", tables);
            _logger?.LogInformation("Table analysis complete: {TableCount} tables analyzed", tables.Count);

            // Description coverage validation (tables, columns, AND measures)
            // Using DescriptionGenerationService.CalculateCoverage which properly tracks all three types
            // IMPORTANT: This is now a WARNING, not an error - autodoc should proceed even with low coverage
            // The documentation will include a coverage warning section to highlight undocumented items
            var coverage = _descriptionGenerationService.CalculateCoverage(context.Model);
            context.SetData("descriptionCoverage", coverage);
            _logger?.LogInformation(
                "Description coverage calculated: Tables={TableCoverage:F1}% ({TablesDescribed}/{TotalTables}), " +
                "Columns={ColumnCoverage:F1}% ({ColumnsDescribed}/{TotalColumns}), " +
                "Measures={MeasureCoverage:F1}% ({MeasuresDescribed}/{TotalMeasures})",
                coverage.TableDescriptionPercentage, coverage.DescribedTables, coverage.TotalTables,
                coverage.ColumnDescriptionPercentage, coverage.DescribedColumns, coverage.TotalColumns,
                coverage.MeasureDescriptionPercentage, coverage.DescribedMeasures, coverage.TotalMeasures);
            
            var minCoverage = context.Request.DescriptionCoverageThreshold;
            if (!context.Request.SkipDescriptionValidation)
            {
                // Column coverage is still more critical, but we only warn to avoid blocking autodoc
                if (coverage.ColumnDescriptionPercentage < minCoverage)
                {
                    var warning = $"Column description coverage is low: {coverage.ColumnDescriptionPercentage:F1}% (recommended {minCoverage}%). Documentation will proceed but column descriptions may be incomplete.";
                    _logger?.LogWarning(warning);
                    result.Warnings.Add(warning);
                }
                
                // Table coverage below threshold is a warning (tables often have no descriptions in real models)
                if (coverage.TableDescriptionPercentage < minCoverage)
                {
                    var warning = $"Table description coverage is low: {coverage.TableDescriptionPercentage:F1}% (recommended {minCoverage}%). Documentation will proceed but table descriptions may be incomplete.";
                    _logger?.LogWarning(warning);
                    result.Warnings.Add(warning);
                }
                
                // Measure coverage warning
                if (coverage.MeasureDescriptionPercentage < minCoverage && coverage.TotalMeasures > 0)
                {
                    var warning = $"Measure description coverage is low: {coverage.MeasureDescriptionPercentage:F1}% (recommended {minCoverage}%). Documentation will proceed but measure descriptions may be incomplete.";
                    _logger?.LogWarning(warning);
                    result.Warnings.Add(warning);
                }
            }

            // Analyze all relationships
            _logger?.LogInformation("Analyzing relationships...");
            var relationships = await _relationshipAnalyzer.AnalyzeRelationshipsAsync(context.Model, cancellationToken);
            context.SetData("relationships", relationships);
            _logger?.LogInformation("Relationship analysis complete: {RelationshipCount} relationships found", relationships.Count);

            // Extract all measures
            _logger?.LogInformation("Extracting measures...");
            var measures = context.Model.Tables
                .Cast<Table>()
                .SelectMany(t => t.Measures.Cast<Measure>())
                .ToList();
            context.SetData("measures", measures);
            _logger?.LogInformation("Measures extracted: {MeasureCount} measures found", measures.Count);

            // Extract all columns
            _logger?.LogInformation("Extracting columns...");
            var columns = context.Model.Tables
                .Cast<Table>()
                .SelectMany(t => t.Columns.Cast<Column>())
                .ToList();
            context.SetData("columns", columns);
            _logger?.LogInformation("Columns extracted: {ColumnCount} columns found", columns.Count);

            // Capture model properties and annotations
            var model = context.Model;
            var annotations = model.Annotations
                .Cast<Annotation>()
                .Select(a => new ModelAnnotation(a.Name, a.Value ?? string.Empty))
                .ToList();

            var queryOrderAnnotation = model.Annotations.Cast<Annotation>()
                .FirstOrDefault(a => a.Name.Equals("PBI_QueryOrder", StringComparison.OrdinalIgnoreCase));
            var queryOrder = new List<string>();
            if (!string.IsNullOrWhiteSpace(queryOrderAnnotation?.Value))
            {
                queryOrder = queryOrderAnnotation!.Value
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(q => q.Trim())
                    .Where(q => !string.IsNullOrWhiteSpace(q))
                    .ToList();
            }

            var modelProperties = new ModelPropertiesSnapshot(
                DatabaseId: model.Database?.ID ?? model.Database?.Name ?? "(unknown)",
                CompatibilityLevel: model.Database?.CompatibilityLevel ?? 1500,
                DefaultCulture: model.Culture,
                DiscourageImplicitMeasures: model.DiscourageImplicitMeasures,
                LastUpdate: model.StructureModifiedTime != default ? (DateTime?)model.StructureModifiedTime : null,
                Annotations: annotations,
                QueryOrder: queryOrder);
            context.SetData("modelProperties", modelProperties);

            // Validate identity consistency early
            var identityValidation = _identityValidator.Validate(context.Request, modelProperties);
            context.SetData("identityValidation", identityValidation);

            // Calculated columns inventory
            var calculatedColumns = new List<CalculatedColumnInfo>();
            foreach (var table in model.Tables.Cast<Table>())
            {
                foreach (var col in table.Columns.Cast<Column>())
                {
                    if (col is CalculatedColumn calc)
                    {
                        calculatedColumns.Add(new CalculatedColumnInfo(
                            table.Name,
                            col.Name,
                            col.DataType.ToString(),
                            calc.Expression ?? string.Empty,
                            col.IsHidden,
                            col.FormatString ?? string.Empty));
                    }
                }
            }
            context.SetData("calculatedColumns", calculatedColumns);

            // Measures with metadata
            var measureInfos = measures.Select(m => new MeasureInfo(
                m.Table?.Name ?? string.Empty,
                m.Name,
                m.Expression ?? string.Empty,
                m.DisplayFolder ?? string.Empty,
                m.IsHidden,
                m.FormatString ?? string.Empty)).ToList();
            context.SetData("measureInfos", measureInfos);

            // Hierarchies
            var hierarchies = new List<HierarchyInfo>();
            foreach (var table in model.Tables.Cast<Table>())
            {
                foreach (var h in table.Hierarchies.Cast<Hierarchy>())
                {
                    var levels = h.Levels.Cast<Level>()
                        .Select(l => new HierarchyLevelInfo(l.Name, l.Ordinal))
                        .ToList();
                    hierarchies.Add(new HierarchyInfo(table.Name, h.Name, h.IsHidden, levels));
                }
            }
            context.SetData("hierarchies", hierarchies);

            // Named expressions / shared M queries
            var namedExpressions = new List<NamedExpressionInfo>();
            foreach (var expr in model.Expressions.Cast<NamedExpression>())
            {
                var kind = expr.Kind.ToString();
                namedExpressions.Add(new NamedExpressionInfo(expr.Name, kind, expr.Expression ?? string.Empty, expr.Description));
            }
            context.SetData("namedExpressions", namedExpressions);

            // RLS roles
            var rlsRoles = new List<RlsRoleInfo>();
            foreach (var role in model.Roles.Cast<ModelRole>())
            {
                var filters = new List<RlsTableFilter>();
                foreach (var perm in role.TablePermissions.Cast<TablePermission>())
                {
                    var expression = perm.FilterExpression ?? string.Empty;
                    filters.Add(new RlsTableFilter(perm.Table.Name, expression));
                }
                rlsRoles.Add(new RlsRoleInfo(role.Name, IsActive: true, filters));
            }
            context.SetData("rlsRoles", rlsRoles);

            // Cultures
            var cultures = model.Cultures.Cast<Culture>()
                .Select(c => new CultureInfoSnapshot(c.Name, c.LinguisticMetadata != null, c.ObjectTranslations?.Count ?? 0))
                .ToList();
            context.SetData("cultures", cultures);

            // Calculated table expressions
            var calcTableExpressions = new List<CalcTableExpressionInfo>();
            foreach (var table in model.Tables.Cast<Table>())
            {
                foreach (var partition in table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
                {
                    if (partition.Source is CalculatedPartitionSource cps)
                    {
                        calcTableExpressions.Add(new CalcTableExpressionInfo(table.Name, cps.Expression ?? string.Empty));
                        break;
                    }
                }
            }
            context.SetData("calcTableExpressions", calcTableExpressions);

            // Relationship issues (M:M and data type mismatches)
            var relationshipIssues = new List<RelationshipIssueInfo>();
            foreach (var rel in relationships)
            {
                if (rel is SingleColumnRelationship scr)
                {
                    if (scr.FromCardinality == RelationshipEndCardinality.Many && scr.ToCardinality == RelationshipEndCardinality.Many)
                    {
                        relationshipIssues.Add(new RelationshipIssueInfo(
                            scr.FromTable.Name, scr.FromColumn.Name,
                            scr.ToTable.Name, scr.ToColumn.Name,
                            "Many-to-Many",
                            "Many-to-many relationship may cause unexpected filter behavior."));
                    }

                    if (scr.FromColumn.DataType != scr.ToColumn.DataType)
                    {
                        relationshipIssues.Add(new RelationshipIssueInfo(
                            scr.FromTable.Name, scr.FromColumn.Name,
                            scr.ToTable.Name, scr.ToColumn.Name,
                            "DataTypeMismatch",
                            $"Data type mismatch: {scr.FromColumn.DataType} -> {scr.ToColumn.DataType}"));
                    }
                }
            }
            context.SetData("relationshipIssues", relationshipIssues);

            // Coverage snapshot
            var docCoverage = new DocumentationCoverage(
                SectionsTotal: 26,
                SectionsCompleted: 26,
                TablesDocumented: tables.Count,
                TablesTotal: modelTableCount,
                ColumnsDocumented: columns.Count,
                ColumnsTotal: columns.Count,
                CalculatedColumnsDocumented: calculatedColumns.Count,
                CalculatedColumnsTotal: calculatedColumns.Count,
                MeasuresDocumented: measures.Count,
                MeasuresTotal: measures.Count,
                NamedExpressionsDocumented: namedExpressions.Count,
                NamedExpressionsTotal: namedExpressions.Count,
                HierarchiesDocumented: hierarchies.Count,
                HierarchiesTotal: hierarchies.Count,
                RelationshipsDocumented: relationships.Count,
                RelationshipsTotal: relationships.Count,
                RlsRolesDocumented: rlsRoles.Count,
                RlsRolesTotal: rlsRoles.Count,
                CulturesDocumented: cultures.Count,
                CulturesTotal: cultures.Count);
            context.SetData("docCoverage", docCoverage);

            // Store basic model statistics (value types stored directly)
            context.SharedState["tableCount"] = tables.Count;
            context.SharedState["relationshipCount"] = relationships.Count;
            context.SharedState["measureCount"] = measures.Count;
            context.SharedState["columnCount"] = columns.Count;

            _logger?.LogInformation(
                "Phase 1 complete: {TableCount} tables, {RelationshipCount} relationships, {MeasureCount} measures, Process: {ProcessName}",
                tables.Count, relationships.Count, measures.Count, processFlow.ProcessName);

            result.Success = true;
            result.Data = new
            {
                TableCount = tables.Count,
                RelationshipCount = relationships.Count,
                MeasureCount = measures.Count,
                ColumnCount = columns.Count
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Phase 1 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }
}
