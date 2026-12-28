using System.Data;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.AnalysisServices.Tabular;
using Tabular = Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Abis;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Documentation;
using TableClassification = PbiMcpServer.Services.Analysis.TableClassification;
using TableStorageInfo = PbiMcpServer.Services.Analysis.TableStorageInfo;
using ColumnStorageInfo = PbiMcpServer.Services.Analysis.ColumnStorageInfo;

namespace PbiMcpServer.Services.Abis;

/// <summary>
/// Collects DMV stats, classifications, TOM descriptions, optional BPA graph suggestions,
/// and bounded DAX samples (distinct column values, scalar measures), then writes them to the ABIS graph via enrich-nodes.
/// </summary>
public interface IAbisGraphAnalyticsEnrichmentService
{
    Task<AbisGraphEnrichmentRunResult> RunAsync(
        AbisGraphEnrichmentOptions options,
        CancellationToken cancellationToken = default);
}

public sealed class AbisGraphAnalyticsEnrichmentService : IAbisGraphAnalyticsEnrichmentService
{
    private const int MaxEnrichmentsPerBatch = 100;
    private static readonly TimeSpan BpaPhaseTimeout = TimeSpan.FromSeconds(45);
    private const int MaxDescriptionChars = 2000;
    private const int MaxReasoningChars = 800;
    private const string AgentHint = "enrich_abis_graph";

    private static readonly System.Text.Json.JsonSerializerOptions DmvJsonOptions = new() { WriteIndented = true };

    private readonly AbisBridgeClient _abisBridgeClient;
    private readonly IWorkspaceContextResolver _workspaceContextResolver;
    private readonly DmvQueryService _dmvQueryService;
    private readonly DaxQueryService _daxQueryService;
    private readonly TomConnectionManager _connectionManager;
    private readonly ITableClassificationService _tableClassificationService;
    private readonly IDaxBpaRulesService _bpaRulesService;
    private readonly DaxBpaRuleEvaluator _bpaEvaluator;
    private readonly IBpaSuggestionEnrichmentService _bpaSuggestionEnrichment;
    private readonly AutodocOutputDirectoryService _outputDirectoryService;

    public AbisGraphAnalyticsEnrichmentService(
        AbisBridgeClient abisBridgeClient,
        IWorkspaceContextResolver workspaceContextResolver,
        DmvQueryService dmvQueryService,
        DaxQueryService daxQueryService,
        TomConnectionManager connectionManager,
        ITableClassificationService tableClassificationService,
        IDaxBpaRulesService bpaRulesService,
        DaxBpaRuleEvaluator bpaEvaluator,
        IBpaSuggestionEnrichmentService bpaSuggestionEnrichment,
        AutodocOutputDirectoryService outputDirectoryService)
    {
        _abisBridgeClient = abisBridgeClient ?? throw new ArgumentNullException(nameof(abisBridgeClient));
        _workspaceContextResolver = workspaceContextResolver ?? throw new ArgumentNullException(nameof(workspaceContextResolver));
        _dmvQueryService = dmvQueryService ?? throw new ArgumentNullException(nameof(dmvQueryService));
        _daxQueryService = daxQueryService ?? throw new ArgumentNullException(nameof(daxQueryService));
        _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
        _tableClassificationService = tableClassificationService ?? throw new ArgumentNullException(nameof(tableClassificationService));
        _bpaRulesService = bpaRulesService ?? throw new ArgumentNullException(nameof(bpaRulesService));
        _bpaEvaluator = bpaEvaluator ?? throw new ArgumentNullException(nameof(bpaEvaluator));
        _bpaSuggestionEnrichment = bpaSuggestionEnrichment ?? throw new ArgumentNullException(nameof(bpaSuggestionEnrichment));
        _outputDirectoryService = outputDirectoryService ?? throw new ArgumentNullException(nameof(outputDirectoryService));
    }

    public async Task<AbisGraphEnrichmentRunResult> RunAsync(
        AbisGraphEnrichmentOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var result = new AbisGraphEnrichmentRunResult();

        // ── Prerequisite 1: PBI Desktop / Analysis Services connection ────────
        if (string.IsNullOrEmpty(_connectionManager.ConnectionString))
        {
            result.Error =
                "Power BI Desktop is not connected — no Analysis Services connection string is set. " +
                "Run 'connect_model' first, then retry enrich_abis_graph.";
            return result;
        }

        Database db;
        Tabular.Model model;
        try
        {
            var server = _connectionManager.GetServer();
            db = server.Databases.Cast<Database>().FirstOrDefault()
                ?? throw new InvalidOperationException(
                    "Analysis Services is reachable but no model database was found. " +
                    "Ensure the Power BI model is loaded in PBI Desktop.");
            model = db.Model;
        }
        catch (Exception ex)
        {
            result.Error =
                $"Power BI Desktop connection failed: {ex.Message} " +
                "Ensure PBI Desktop is open with the model loaded, then run 'connect_model' to reconnect.";
            return result;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // ── Prerequisite 2: ABIS bridge health ───────────────────────────────
        var health = await _abisBridgeClient.CheckHealthAsync(cancellationToken).ConfigureAwait(false);
        if (!health.Success)
        {
            result.Error =
                $"ABIS Desktop bridge is not reachable: {health.Message ?? "connection refused"}. " +
                "Ensure ABIS Desktop is running (port 8765).";
            return result;
        }

        // ── Prerequisite 3: ABIS workspace/graph context ──────────────────────
        WorkspaceContext context;
        try
        {
            context = await _workspaceContextResolver.GetFullContextAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result.Error =
                $"ABIS workspace/graph context unavailable: {ex.Message} " +
                "Call abis_list_workspaces and select the target workspace/graph first.";
            return result;
        }

        result.WorkspaceId = context.WorkspaceId;
        result.GraphId = context.GraphId;

        cancellationToken.ThrowIfCancellationRequested();

        // ── Phase 1: Collect local data (DMV/TOM — no HTTP needed) ───────────
        var pending = new List<AbisGraphEnrichment>();
        var skippedUnmapped = 0;

        var dmvTables = options.Includes.Contains("dmv_table_stats")
            ? await _dmvQueryService.GetTableStorageInfoAsync(cancellationToken).ConfigureAwait(false)
            : new List<TableStorageInfo>();

        var allDmvColumns = options.Includes.Contains("dmv_column_stats")
            ? await _dmvQueryService.GetColumnStorageInfoAsync(cancellationToken).ConfigureAwait(false)
            : new List<ColumnStorageInfo>();

        // Capped list used for graph node enrichments; full list written to the metafile.
        var dmvColumns = allDmvColumns
            .OrderByDescending(x => x.DictionarySize)
            .Take(Math.Max(1, options.MaxColumnDmvNodes))
            .ToList();

        var classified = options.Includes.Contains("classifications")
            ? await _tableClassificationService.ClassifyTablesAsync(model, cancellationToken).ConfigureAwait(false)
            : new List<TableClassification>();

        var daxColumns = options.Includes.Contains("dax_distinct_samples")
            ? model.Tables
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(t => t.Columns.Cast<Tabular.Column>()
                    .Where(c => (c is Tabular.DataColumn or Tabular.CalculatedColumn) && !c.IsHidden)
                    .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(c => (Table: t, Column: c)))
                .Take(Math.Max(1, options.MaxDistinctColumnsTotal))
                .ToList()
            : new List<(Table Table, Tabular.Column Column)>();

        var measuresForScalar = options.Includes.Contains("measure_scalar_values")
            ? model.Tables.SelectMany(tb => tb.Measures.Cast<Measure>())
                .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Max(1, options.MaxMeasuresScalar))
                .ToList()
            : new List<Measure>();

        cancellationToken.ThrowIfCancellationRequested();

        // ── Phase 2: Build node-resolve specs ────────────────────────────────
        // standardizedType + label only — never source-specific properties.
        var resolveSpecs = new List<AbisNodeResolveSpec>();
        void AddTableSpec(string name) => resolveSpecs.Add(new AbisNodeResolveSpec { StandardizedType = "table", Label = name });
        void AddColumnSpec(string tbl, string col) => resolveSpecs.Add(new AbisNodeResolveSpec { StandardizedType = "column", Label = $"{col} ({tbl})" });
        void AddMeasureSpec(string name) => resolveSpecs.Add(new AbisNodeResolveSpec { StandardizedType = "measure", Label = name });

        if (options.Includes.Contains("model_summary")) AddTableSpec(db.Name);
        foreach (var t in dmvTables) AddTableSpec(t.TableName);
        foreach (var c in dmvColumns) AddColumnSpec(c.TableName, c.ColumnName);
        foreach (var c in classified) AddTableSpec(c.TableName);
        if (options.Includes.Contains("descriptions"))
        {
            foreach (Table t in model.Tables)
            {
                if (!string.IsNullOrWhiteSpace(t.Description)) AddTableSpec(t.Name);
                foreach (Column col in t.Columns)
                    if (!string.IsNullOrWhiteSpace(col.Description)) AddColumnSpec(t.Name, col.Name);
                foreach (Measure m in t.Measures)
                    if (!string.IsNullOrWhiteSpace(m.Description)) AddMeasureSpec(m.Name);
            }
        }
        foreach (var (t, col) in daxColumns) AddColumnSpec(t.Name, col.Name);
        foreach (var m in measuresForScalar) AddMeasureSpec(m.Name);

        var uniqueSpecs = resolveSpecs
            .GroupBy(s => $"{s.StandardizedType}:{s.Label}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        // ── Phase 3: Resolve node IDs (bulk only) ────────────────────────────
        var idLookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        cancellationToken.ThrowIfCancellationRequested();

        var bulkResult = await _abisBridgeClient
            .ResolveNodesBulkAsync(context.WorkspaceId, context.GraphId, uniqueSpecs, cancellationToken)
            .ConfigureAwait(false);

        if (!bulkResult.Success)
        {
            result.Error =
                $"ABIS node resolution failed via resolve-nodes-bulk: {bulkResult.Error ?? "unknown error"}. " +
                "No fallback query path is used.";
            return result;
        }

        foreach (var r in bulkResult.Resolved)
        {
            if (!string.IsNullOrEmpty(r.NodeId))
                idLookup[$"{r.StandardizedType}:{r.Label}"] = r.NodeId!;
        }

        cancellationToken.ThrowIfCancellationRequested();

        string? LookupTable(string name) =>
            idLookup.TryGetValue($"table:{name}", out var id) ? id : null;
        string? LookupColumn(string tbl, string col) =>
            idLookup.TryGetValue($"column:{col} ({tbl})", out var id) ? id : null;
        string? LookupMeasure(string name) =>
            idLookup.TryGetValue($"measure:{name}", out var id) ? id : null;

        // ── Phase 4: Build enrichment payloads ──────────────────────────────

        // ── model_summary ─────────────────────────────────────────────────────
        if (options.Includes.Contains("model_summary"))
        {
            var id = LookupTable(db.Name);
            if (string.IsNullOrEmpty(id))
                skippedUnmapped++;
            else
            {
                var payload = System.Text.Json.JsonSerializer.Serialize(new
                {
                    source = "model_summary",
                    database_name = db.Name,
                    table_count = model.Tables.Count,
                    relationship_count = model.Relationships.Count,
                    culture = model.Culture,
                });
                pending.Add(MakeEnrichment(id, "node", payload, "abis:model_summary"));
            }
        }

        // ── dmv_table_stats ───────────────────────────────────────────────────
        foreach (var t in dmvTables)
        {
            var id = LookupTable(t.TableName);
            if (string.IsNullOrEmpty(id)) { skippedUnmapped++; continue; }
            var payload = System.Text.Json.JsonSerializer.Serialize(new
            {
                source = "dmv_table_stats",
                table = t.TableName,
                row_count = t.RowCount,
                size_mb = Math.Round(t.SizeMb, 3),
                dictionary_size_mb = Math.Round(t.DictionarySize / (1024.0 * 1024.0), 3),
            });
            pending.Add(MakeEnrichment(id, "node", payload, "abis:dmv", "abis:table_stats"));
        }

        // ── dmv_column_stats ──────────────────────────────────────────────────
        foreach (var c in dmvColumns)
        {
            var id = LookupColumn(c.TableName, c.ColumnName);
            if (string.IsNullOrEmpty(id)) { skippedUnmapped++; continue; }
            var payload = System.Text.Json.JsonSerializer.Serialize(new
            {
                source = "dmv_column_stats",
                table = c.TableName,
                column = c.ColumnName,
                dictionary_kb = Math.Round(c.DictionarySize / 1024.0, 2),
                encoding = c.Encoding,
                data_type = c.DataType,
            });
            pending.Add(MakeEnrichment(id, "node", payload, "abis:dmv", "abis:column_stats"));
        }

        // ── classifications ───────────────────────────────────────────────────
        foreach (var c in classified)
        {
            var id = LookupTable(c.TableName);
            if (string.IsNullOrEmpty(id)) { skippedUnmapped++; continue; }
            var reasoning = c.Reasoning.Length <= MaxReasoningChars ? c.Reasoning : c.Reasoning[..MaxReasoningChars] + "…";
            var payload = System.Text.Json.JsonSerializer.Serialize(new
            {
                source = "table_classification",
                category = c.Category.ToString(),
                confidence_score = c.ConfidenceScore,
                confidence_level = c.ConfidenceLevel,
                reasoning,
                incoming_relationships = c.IncomingRelationships,
                outgoing_relationships = c.OutgoingRelationships,
            });
            pending.Add(MakeEnrichment(id, "node", payload, "abis:classification"));
        }

        // ── descriptions ──────────────────────────────────────────────────────
        if (options.Includes.Contains("descriptions"))
        {
            foreach (Table t in model.Tables)
            {
                if (!string.IsNullOrWhiteSpace(t.Description))
                {
                    var id = LookupTable(t.Name);
                    if (!string.IsNullOrEmpty(id))
                    {
                        var text = Truncate(t.Description, MaxDescriptionChars);
                        var payload = System.Text.Json.JsonSerializer.Serialize(new { source = "tom_description", entity = "Table", text });
                        pending.Add(MakeEnrichment(id, "node", payload, "abis:description", "abis:tom"));
                    }
                    else skippedUnmapped++;
                }

                foreach (Column col in t.Columns)
                {
                    if (string.IsNullOrWhiteSpace(col.Description)) continue;
                    var cid = LookupColumn(t.Name, col.Name);
                    if (!string.IsNullOrEmpty(cid))
                    {
                        var text = Truncate(col.Description, MaxDescriptionChars);
                        var payload = System.Text.Json.JsonSerializer.Serialize(new { source = "tom_description", entity = "Column", table = t.Name, text });
                        pending.Add(MakeEnrichment(cid, "node", payload, "abis:description", "abis:tom"));
                    }
                    else skippedUnmapped++;
                }

                foreach (Measure m in t.Measures)
                {
                    if (string.IsNullOrWhiteSpace(m.Description)) continue;
                    var mid = LookupMeasure(m.Name);
                    if (!string.IsNullOrEmpty(mid))
                    {
                        var text = Truncate(m.Description, MaxDescriptionChars);
                        var payload = System.Text.Json.JsonSerializer.Serialize(new { source = "tom_description", entity = "Measure", table = t.Name, text });
                        pending.Add(MakeEnrichment(mid, "node", payload, "abis:description", "abis:tom"));
                    }
                    else skippedUnmapped++;
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        // ── dax_distinct_samples ──────────────────────────────────────────────
        foreach (var (t, col) in daxColumns)
        {
            var cid = LookupColumn(t.Name, col.Name);
            if (string.IsNullOrEmpty(cid)) { skippedUnmapped++; continue; }

            var tableLit = $"'{EscapeDaxIdentifier(t.Name)}'";
            var colBr = EscapeDaxColumnName(col.Name);
            var dax = $"EVALUATE TOPN({options.DistinctValuesPerColumn}, VALUES({tableLit}[{colBr}]), {tableLit}[{colBr}], 1)";

            try
            {
                var dt = await _daxQueryService.ExecuteQueryAsync(dax, cancellationToken).ConfigureAwait(false);
                var values = ExtractFirstColumnStrings(dt);
                var payload = System.Text.Json.JsonSerializer.Serialize(new
                {
                    source = "dax_distinct_sample",
                    table = t.Name,
                    column = col.Name,
                    value_count = values.Count,
                    values,
                    note = "Unfiltered sample; TOPN by sort order, not random.",
                });
                pending.Add(MakeEnrichment(cid, "node", payload, "abis:dax_sample", "abis:distinct_values"));
            }
            catch (Exception ex)
            {
                result.DaxSampleErrors.Add($"{t.Name}[{col.Name}]: {ex.Message}");
            }
        }

        // ── measure_scalar_values ─────────────────────────────────────────────
        const int chunk = 12;
        for (var i = 0; i < measuresForScalar.Count; i += chunk)
        {
            var chunkList = measuresForScalar.Skip(i).Take(chunk).ToList();
            var parts = new List<string>();
            foreach (var m in chunkList)
            {
                if (m.Parent is not Table table) continue;
                parts.Add($"\"{EscapeDaxString(m.Name)}\", {MeasureDaxRef(table.Name, m.Name)}");
            }
            if (parts.Count == 0) continue;

            var dax = "EVALUATE ROW(\n    " + string.Join(",\n    ", parts) + "\n)";
            try
            {
                var dt = await _daxQueryService.ExecuteQueryAsync(dax, cancellationToken).ConfigureAwait(false);
                if (dt.Rows.Count != 1) { result.DaxSampleErrors.Add($"measure_scalar batch: expected 1 row, got {dt.Rows.Count}."); continue; }

                var row = dt.Rows[0];
                var scalars = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                foreach (System.Data.DataColumn c in dt.Columns)
                {
                    var v = row[c];
                    scalars[c.ColumnName] = v == null || v == DBNull.Value ? null : Convert.ToString(v);
                }

                foreach (var m in chunkList)
                {
                    var mid = LookupMeasure(m.Name);
                    if (string.IsNullOrEmpty(mid)) { skippedUnmapped++; continue; }
                    scalars.TryGetValue(m.Name, out var scalarStr);
                    var payload = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        source = "measure_scalar_unfiltered",
                        measure = m.Name,
                        formatted_value = scalarStr,
                        note = "Scalar evaluated in model context without external filters.",
                    });
                    pending.Add(MakeEnrichment(mid, "node", payload, "abis:dax_sample", "abis:measure_value"));
                }
            }
            catch (Exception ex)
            {
                result.DaxSampleErrors.Add($"measure_scalar batch: {ex.Message}");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        // ── Phase 5: Flush enrichments to ABIS graph ────────────────────────
        var (written, batches, flushErrors) = await FlushEnrichmentsAsync(context, pending, cancellationToken).ConfigureAwait(false);
        result.EnrichmentsWritten = written;
        result.EnrichmentsSkippedUnmapped = skippedUnmapped;
        result.BatchesSent = batches;

        if (flushErrors.Count > 0)
            result.DaxSampleErrors.AddRange(flushErrors);

        // ── Phase 5b: Write DMV metafile to disk ─────────────────────────────
        if (dmvTables.Count > 0 || allDmvColumns.Count > 0)
        {
            try
            {
                result.DmvMetafilePath = await WriteDmvMetafileAsync(
                    context.WorkspaceId,
                    context.GraphId,
                    dmvTables,
                    allDmvColumns,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                result.DaxSampleErrors.Add($"[dmv_metafile] Write failed: {ex.Message}");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (options.Includes.Contains("bpa_violations"))
        {
            using var bpaCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            bpaCts.CancelAfter(BpaPhaseTimeout);
            try
            {
                var rules = await _bpaRulesService.GetRulesAsync(bpaCts.Token).ConfigureAwait(false);
                var bpa = await _bpaEvaluator.EvaluateAsync(db, rules, bpaCts.Token).ConfigureAwait(false);
                var enrich = await _bpaSuggestionEnrichment.EnrichAsync(bpa, bpaCts.Token).ConfigureAwait(false);

                result.Bpa = new BpaEnrichmentSubResult
                {
                    Success = enrich.Success,
                    EnrichedCount = enrich.EnrichedCount,
                    SkippedCount = enrich.SkippedCount,
                    Error = enrich.Error,
                };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && bpaCts.IsCancellationRequested)
            {
                result.Bpa = new BpaEnrichmentSubResult
                {
                    Success = false,
                    Error =
                        $"BPA enrichment timed out after {BpaPhaseTimeout.TotalSeconds:0}s. " +
                        "Run enrich_abis_graph without bpa_violations (default) or run BPA persistence separately.",
                };
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                result.Bpa = new BpaEnrichmentSubResult
                {
                    Success = false,
                    Error = $"BPA enrichment failed: {ex.Message}",
                };
            }
        }

        result.Success = written > 0 || pending.Count == 0;
        if (!result.Success && result.Error == null)
            result.Error = $"No enrichments written. {flushErrors.Count} batch error(s). {skippedUnmapped} nodes unmapped.";

        return result;
    }

    private async Task<string> WriteDmvMetafileAsync(
        string workspaceId,
        string graphId,
        List<TableStorageInfo> tables,
        List<ColumnStorageInfo> columns,
        CancellationToken cancellationToken)
    {
        var outputDir = _outputDirectoryService.GetOrCreateWorkspaceDirectory(workspaceId);
        var filePath = Path.Combine(outputDir, AutodocOutputDirectoryService.FileNames.DmvStatsJson);

        var payload = new
        {
            generated_at = DateTime.UtcNow.ToString("o"),
            workspace_id = workspaceId,
            graph_id = graphId,
            summary = new
            {
                total_tables = tables.Count,
                total_columns = columns.Count,
                total_rows = tables.Sum(t => t.RowCount),
                total_size_mb = Math.Round(tables.Sum(t => t.SizeMb), 3),
                total_dictionary_size_mb = Math.Round(columns.Sum(c => c.DictionarySize) / (1024.0 * 1024.0), 3),
            },
            tables = tables.Select(t => new
            {
                table = t.TableName,
                row_count = t.RowCount,
                size_mb = Math.Round(t.SizeMb, 3),
                dictionary_size_mb = Math.Round(t.DictionarySize / (1024.0 * 1024.0), 3),
            }),
            columns = columns
                .OrderByDescending(c => c.DictionarySize)
                .Select(c => new
                {
                    table = c.TableName,
                    column = c.ColumnName,
                    data_type = c.DataType,
                    encoding = c.Encoding,
                    column_type = c.ColumnType,
                    dictionary_kb = Math.Round(c.DictionarySizeKb, 2),
                }),
        };

        var json = System.Text.Json.JsonSerializer.Serialize(payload, DmvJsonOptions);
        await File.WriteAllTextAsync(filePath, json, cancellationToken).ConfigureAwait(false);
        return filePath;
    }

    private static AbisGraphEnrichment MakeEnrichment(string entityId, string entityType, string aiProperty, params string[] tags)
    {
        return new AbisGraphEnrichment
        {
            EntityId = entityId,
            EntityType = entityType,
            AiProperty = aiProperty,
            AiTags = tags.Length > 0 ? tags.ToList() : new List<string> { "abis:enrichment" },
        };
    }

    private async Task<(int written, int batches, List<string> errors)> FlushEnrichmentsAsync(
        WorkspaceContext context,
        List<AbisGraphEnrichment> pending,
        CancellationToken cancellationToken)
    {
        var written = 0;
        var batches = 0;
        var errors = new List<string>();
        var consecutiveBridgeFailures = 0;

        for (var i = 0; i < pending.Count; i += MaxEnrichmentsPerBatch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (consecutiveBridgeFailures >= 2)
            {
                var remaining = (int)Math.Ceiling((pending.Count - i) / (double)MaxEnrichmentsPerBatch);
                errors.Add($"[flush] Bridge unreachable — skipped {remaining} remaining batch(es).");
                break;
            }

            var batch = pending.Skip(i).Take(MaxEnrichmentsPerBatch).ToList();
            var request = new AbisGraphEnrichRequest
            {
                WorkspaceId = context.WorkspaceId,
                GraphId = context.GraphId,
                Operation = "write",
                AgentHint = AgentHint,
                Enrichments = batch,
            };

            try
            {
                var response = await _abisBridgeClient.EnrichGraphNodesWriteAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.Success)
                {
                    written += batch.Count;
                    batches++;
                    consecutiveBridgeFailures = 0;
                }
                else
                {
                    consecutiveBridgeFailures++;
                    errors.Add($"[flush] Batch {batches + 1} failed: {response.Error ?? response.Warning ?? "unknown"}");
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                consecutiveBridgeFailures++;
                errors.Add($"[flush] Batch {batches + 1} exception: {ex.Message}");
            }
        }

        return (written, batches, errors);
    }

    private static List<string> ExtractFirstColumnStrings(DataTable dt)
    {
        var list = new List<string>();
        if (dt.Columns.Count == 0 || dt.Rows.Count == 0)
            return list;

        var col = dt.Columns[0];
        foreach (DataRow row in dt.Rows)
        {
            var v = row[col];
            if (v == null || v == DBNull.Value)
                list.Add("");
            else
                list.Add(Convert.ToString(v) ?? "");
        }

        return list;
    }

    private static string Truncate(string s, int max)
    {
        if (s.Length <= max)
            return s;
        return s[..max] + "…";
    }

    private static string EscapeDaxIdentifier(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal).Replace("]", "]]", StringComparison.Ordinal);

    private static string EscapeDaxColumnName(string value) =>
        value.Replace("]", "]]", StringComparison.Ordinal);

    private static string EscapeDaxString(string value) =>
        value.Replace("\"", "\"\"", StringComparison.Ordinal);

    private static string MeasureDaxRef(string tableName, string measureName)
    {
        var t = EscapeDaxIdentifier(tableName);
        var m = EscapeDaxColumnName(measureName);
        return $"'{t}'[{m}]";
    }
}
