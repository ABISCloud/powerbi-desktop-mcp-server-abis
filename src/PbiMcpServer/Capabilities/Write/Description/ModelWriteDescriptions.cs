using System.Text.Json;
using System.Linq;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Metadata;
using PbiMcpServer.Services.Documentation;
using TOM = Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Capabilities.Write.Description;

/// <summary>
/// Writes descriptions back to Power BI model for tables, columns, and measures.
/// This is a standalone capability that requires explicit user confirmation.
/// 
/// Use this tool after auto_document_project to persist AI-generated descriptions
/// to the model so they're available in Power BI Desktop and future documentation.
/// </summary>
public class ModelWriteDescriptions : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly TomConnectionManager _connectionManager;
    private readonly DescriptionsPersistence _descriptionsPersistence;
    private readonly FileLogger? _logger;

    public string Name => "model.writeDescriptions";

    public ModelWriteDescriptions(
        IModelOperations modelOperations,
        TomConnectionManager connectionManager,
        DescriptionsPersistence descriptionsPersistence,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _connectionManager = connectionManager;
        _descriptionsPersistence = descriptionsPersistence;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        // #region agent log
        // #endregion
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Writing descriptions back to Power BI model...");

            // Parse parameters
            bool confirmWrite = false;
            List<TableDescriptionInput>? tables = null;
            List<ColumnDescriptionInput>? columns = null;
            List<MeasureDescriptionInput>? measures = null;
            bool overwriteExisting = false;
            string? workspaceId = null;
            var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            if (parameters.HasValue)
            {
                if (parameters.Value.TryGetProperty("confirm", out var confirmProp))
                    confirmWrite = confirmProp.GetBoolean();

                if (parameters.Value.TryGetProperty("overwriteExisting", out var overwriteProp))
                    overwriteExisting = overwriteProp.GetBoolean();

                if (parameters.Value.TryGetProperty("tables", out var tablesProp))
                    tables = JsonSerializer.Deserialize<List<TableDescriptionInput>>(tablesProp.GetRawText(), jsonOptions);

                if (parameters.Value.TryGetProperty("columns", out var columnsProp))
                    columns = JsonSerializer.Deserialize<List<ColumnDescriptionInput>>(columnsProp.GetRawText(), jsonOptions);

                if (parameters.Value.TryGetProperty("measures", out var measuresProp))
                    measures = JsonSerializer.Deserialize<List<MeasureDescriptionInput>>(measuresProp.GetRawText(), jsonOptions);

                if (parameters.Value.TryGetProperty("workspaceId", out var workspaceProp))
                    workspaceId = workspaceProp.GetString();
            }

            // If no explicit descriptions were provided, attempt to load from persisted autodoc context
            var hasExplicitDescriptions =
                (tables != null && tables.Count > 0) ||
                (columns != null && columns.Count > 0) ||
                (measures != null && measures.Count > 0);

            // #region agent log
            // #endregion
            if (!hasExplicitDescriptions)
            {
                if (string.IsNullOrWhiteSpace(workspaceId))
                {
                    return new
                    {
                        success = false,
                        error = "No descriptions provided. Provide tables/columns/measures arrays or specify workspaceId to load generated descriptions from autodoc context.",
                        guidance = new
                        {
                            message = "Run auto_document_project to generate descriptions, then call write_model_descriptions with workspaceId and confirm=true.",
                            suggestedAction = "Call auto_document_project, then rerun write_model_descriptions with workspaceId and confirm=true.",
                            tool = "auto_document_project"
                        }
                    };
                }

                // #region agent log
                // #endregion
                if (!_descriptionsPersistence.Exists(workspaceId))
                {
                    // #region agent log
                    // #endregion
                    return new
                    {
                        success = false,
                        error = "No generated descriptions found for this workspace.",
                        guidance = new
                        {
                            message = "Please run auto_document_project first to generate descriptions.",
                            suggestedAction = "Call auto_document_project tool to analyze the model and generate descriptions.",
                            tool = "auto_document_project",
                            reason = "The tool needs generated descriptions from auto_document_project to write to the model."
                        }
                    };
                }

                // #region agent log
                // #endregion
                var generatedDescriptions = _descriptionsPersistence.Load(workspaceId);
                // #region agent log
                // #endregion
                if (generatedDescriptions == null || generatedDescriptions.TotalGenerated == 0)
                {
                    return new
                    {
                        success = false,
                        error = "Generated descriptions file exists but could not be loaded or is empty.",
                        guidance = new
                        {
                            message = "Re-run auto_document_project to regenerate descriptions.",
                            suggestedAction = "Call auto_document_project, then retry write_model_descriptions.",
                            tool = "auto_document_project"
                        }
                    };
                }

                tables = generatedDescriptions.Tables
                    .Select(t => new TableDescriptionInput { TableName = t.TableName, Description = t.Description })
                    .ToList();

                columns = generatedDescriptions.Columns
                    .Select(c => new ColumnDescriptionInput
                    {
                        TableName = c.TableName,
                        ColumnName = c.ColumnName ?? string.Empty,
                        Description = c.Description
                    })
                    .ToList();

                measures = generatedDescriptions.Measures
                    .Select(m => new MeasureDescriptionInput
                    {
                        TableName = m.TableName,
                        MeasureName = m.MeasureName ?? string.Empty,
                        Description = m.Description
                    })
                    .ToList();
            }

            // Validate we have something to write
            var totalItems = (tables?.Count ?? 0) + (columns?.Count ?? 0) + (measures?.Count ?? 0);
            if (totalItems == 0)
            {
                return new
                {
                    success = false,
                    error = "No descriptions provided or available in the autodoc context.",
                    guidance = new
                    {
                        message = "Run auto_document_project to generate descriptions or provide explicit tables/columns/measures arrays.",
                        suggestedAction = "Call auto_document_project, then rerun write_model_descriptions with workspaceId and confirm=true.",
                        tool = "auto_document_project"
                    }
                };
            }

            // Require explicit confirmation
            if (!confirmWrite)
            {
                return new
                {
                    success = false,
                    requiresConfirmation = true,
                    message = "This operation will write descriptions to the Power BI model. " +
                              "Please call this tool again with 'confirm: true' to proceed.",
                    pendingChanges = new
                    {
                        tableDescriptions = tables?.Count ?? 0,
                        columnDescriptions = columns?.Count ?? 0,
                        measureDescriptions = measures?.Count ?? 0
                    },
                    warning = "Descriptions will be written to the live model. " +
                             "If overwriteExisting is false (default), existing descriptions will NOT be overwritten."
                };
            }

            // #region agent log
            // #endregion
            // Ensure model connection. NOTE: do not call RefreshModel() here (unlike an earlier version
            // of this method did) -- it unconditionally clears IModelOperations' cached Model reference,
            // which is NOT what every other write capability does (they just call EnsureConnected()) and
            // was the prime suspect for why this tool's writes were observed to survive
            // transaction_rollback when every other write tool's did not (see MCP_LIVE_MODEL_AUDIT.md,
            // finding H3). EnsureConnected() alone still guarantees a valid, connected model.
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();
            // #region agent log
            // #endregion

            var results = new WriteDescriptionsResult();

            // Write table descriptions
            if (tables != null && tables.Count > 0)
            {
                if (_logger != null)
                    await _logger.LogInfoAsync($"Writing descriptions for {tables.Count} tables...");
                foreach (var tableDesc in tables)
                {
                    try
                    {
                        if (!model.Tables.Contains(tableDesc.TableName))
                        {
                            results.Errors.Add($"Table '{tableDesc.TableName}' not found in model");
                            results.TablesSkipped++;
                            continue;
                        }

                        var tomTable = model.Tables[tableDesc.TableName];
                        
                        // Skip if existing description and not overwriting
                        if (!overwriteExisting && !string.IsNullOrWhiteSpace(tomTable.Description))
                        {
                            results.TablesSkipped++;
                            results.SkipReasons.Add(new SkipRecord(tableDesc.TableName, "existing description preserved (overwriteExisting=false)"));
                            continue;
                        }

                        // Skip if description is too short or generic
                        if (IsGenericDescription(tableDesc.Description, out var tableSkipReason))
                        {
                            results.TablesSkipped++;
                            results.SkipReasons.Add(new SkipRecord(tableDesc.TableName, tableSkipReason));
                            continue;
                        }

                        tomTable.Description = tableDesc.Description ?? string.Empty;
                        results.TablesUpdated++;
                    }
                    catch (Exception ex)
                    {
                        results.Errors.Add($"Failed to update table '{tableDesc.TableName}': {ex.Message}");
                        results.TablesSkipped++;
                    }
                }
            }

            // Write column descriptions
            if (columns != null && columns.Count > 0)
            {
                if (_logger != null)
                    await _logger.LogInfoAsync($"Writing descriptions for {columns.Count} columns...");
                foreach (var colDesc in columns)
                {
                    try
                    {
                        if (!model.Tables.Contains(colDesc.TableName))
                        {
                            results.Errors.Add($"Table '{colDesc.TableName}' not found for column '{colDesc.ColumnName}'");
                            results.ColumnsSkipped++;
                            continue;
                        }

                        var tomTable = model.Tables[colDesc.TableName];
                        if (!tomTable.Columns.Contains(colDesc.ColumnName))
                        {
                            results.Errors.Add($"Column '{colDesc.TableName}.{colDesc.ColumnName}' not found in model");
                            results.ColumnsSkipped++;
                            continue;
                        }

                        var tomColumn = tomTable.Columns[colDesc.ColumnName];
                        
                        // Skip if existing description and not overwriting
                        if (!overwriteExisting && !string.IsNullOrWhiteSpace(tomColumn.Description))
                        {
                            results.ColumnsSkipped++;
                            results.SkipReasons.Add(new SkipRecord($"{colDesc.TableName}.{colDesc.ColumnName}", "existing description preserved (overwriteExisting=false)"));
                            continue;
                        }

                        // Skip if description is too short or generic
                        if (IsGenericDescription(colDesc.Description, out var colSkipReason))
                        {
                            results.ColumnsSkipped++;
                            results.SkipReasons.Add(new SkipRecord($"{colDesc.TableName}.{colDesc.ColumnName}", colSkipReason));
                            continue;
                        }

                        tomColumn.Description = colDesc.Description ?? string.Empty;
                        results.ColumnsUpdated++;
                    }
                    catch (Exception ex)
                    {
                        results.Errors.Add($"Failed to update column '{colDesc.TableName}.{colDesc.ColumnName}': {ex.Message}");
                        results.ColumnsSkipped++;
                    }
                }
            }

            // Write measure descriptions
            if (measures != null && measures.Count > 0)
            {
                if (_logger != null)
                    await _logger.LogInfoAsync($"Writing descriptions for {measures.Count} measures...");
                foreach (var measureDesc in measures)
                {
                    try
                    {
                        if (!model.Tables.Contains(measureDesc.TableName))
                        {
                            results.Errors.Add($"Table '{measureDesc.TableName}' not found for measure '{measureDesc.MeasureName}'");
                            results.MeasuresSkipped++;
                            continue;
                        }

                        var tomTable = model.Tables[measureDesc.TableName];
                        var tomMeasure = tomTable.Measures.Cast<TOM.Measure>()
                            .FirstOrDefault(m => m.Name.Equals(measureDesc.MeasureName, StringComparison.OrdinalIgnoreCase));
                        
                        if (tomMeasure == null)
                        {
                            results.Errors.Add($"Measure '{measureDesc.TableName}.{measureDesc.MeasureName}' not found in model");
                            results.MeasuresSkipped++;
                            continue;
                        }
                        
                        // Skip if existing description and not overwriting
                        if (!overwriteExisting && !string.IsNullOrWhiteSpace(tomMeasure.Description))
                        {
                            results.MeasuresSkipped++;
                            results.SkipReasons.Add(new SkipRecord($"{measureDesc.TableName}.{measureDesc.MeasureName}", "existing description preserved (overwriteExisting=false)"));
                            continue;
                        }

                        // Skip if description is too short or generic
                        if (IsGenericDescription(measureDesc.Description, out var measureSkipReason))
                        {
                            results.MeasuresSkipped++;
                            results.SkipReasons.Add(new SkipRecord($"{measureDesc.TableName}.{measureDesc.MeasureName}", measureSkipReason));
                            continue;
                        }

                        tomMeasure.Description = measureDesc.Description ?? string.Empty;
                        results.MeasuresUpdated++;
                    }
                    catch (Exception ex)
                    {
                        results.Errors.Add($"Failed to update measure '{measureDesc.TableName}.{measureDesc.MeasureName}': {ex.Message}");
                        results.MeasuresSkipped++;
                    }
                }
            }

            // Save changes if any updates were made
            var totalUpdates = results.TablesUpdated + results.ColumnsUpdated + results.MeasuresUpdated;
            if (totalUpdates > 0)
            {
                if (_logger != null)
                    await _logger.LogInfoAsync($"Saving {totalUpdates} description updates to model...");
                await _modelOperations.SaveChangesAsync(cancellationToken);
                if (_logger != null)
                    await _logger.LogInfoAsync($"Successfully saved {totalUpdates} descriptions to model");

                // Note: no explicit RefreshModel() here -- SaveChangesAsync() already refreshes/reconnects
                // internally as needed. An extra unconditional RefreshModel() call at this point is not
                // required for subsequent reads to see the update, and was removed (see note above and
                // MCP_LIVE_MODEL_AUDIT.md, finding H3).
            }
            else
            {
                if (_logger != null)
                    await _logger.LogInfoAsync("No descriptions to update - all were skipped (existing, generic, or errors)");
            }

            return new
            {
                success = true,
                results = new
                {
                    tablesUpdated = results.TablesUpdated,
                    tablesSkipped = results.TablesSkipped,
                    columnsUpdated = results.ColumnsUpdated,
                    columnsSkipped = results.ColumnsSkipped,
                    measuresUpdated = results.MeasuresUpdated,
                    measuresSkipped = results.MeasuresSkipped,
                    totalUpdated = totalUpdates,
                    errors = results.Errors.Count > 0 ? results.Errors : null,
                    skippedItems = results.SkipReasons.Count > 0
                        ? results.SkipReasons.Select(s => new { item = s.Item, skipReason = s.Reason }).ToList()
                        : null
                },
                message = totalUpdates > 0 
                    ? $"Successfully wrote {totalUpdates} descriptions to model ({results.TablesUpdated} tables, {results.ColumnsUpdated} columns, {results.MeasuresUpdated} measures)"
                    : "No descriptions were written - all items were skipped (already have descriptions, too short, or errors)"
            };
        }
        catch (Exception ex)
        {
            // #region agent log
            // #endregion
            if (_logger != null)
                await _logger.LogErrorAsync($"Error writing descriptions: {ex.Message}");
            return new
            {
                success = false,
                error = ex.Message
            };
        }
    }

    /// <summary>
    /// Checks if a description is a generic placeholder that should not be written.
    /// Empty string is NOT considered generic — it is an intentional clear operation.
    /// </summary>
    private static bool IsGenericDescription(string? description, out string skipReason)
    {
        skipReason = string.Empty;

        // null treated as "no value provided" — skip
        if (description == null)
        {
            skipReason = "null description";
            return true;
        }

        // Empty string = intentional clear — allow through
        if (description.Length == 0)
            return false;

        var genericPatterns = new[]
        {
            "Business data field",
            "Unique identifier",
            "Timestamp or date value",
            "Current status or state",
            "Numeric count or quantity",
            "Descriptive name or title",
            "*No description*",
            "No description",
            "TBD",
            "TODO",
            "N/A"
        };

        if (genericPatterns.Any(pattern => description.Equals(pattern, StringComparison.OrdinalIgnoreCase)))
        {
            skipReason = $"generic placeholder: \"{description}\"";
            return true;
        }

        if (description.Length < 20)
        {
            skipReason = $"description too short (min 20 chars, got {description.Length})";
            return true;
        }

        return false;
    }

    private class WriteDescriptionsResult
    {
        public int TablesUpdated { get; set; }
        public int TablesSkipped { get; set; }
        public int ColumnsUpdated { get; set; }
        public int ColumnsSkipped { get; set; }
        public int MeasuresUpdated { get; set; }
        public int MeasuresSkipped { get; set; }
        public List<string> Errors { get; } = new();
        public List<SkipRecord> SkipReasons { get; } = new();
    }

    private record SkipRecord(string Item, string Reason);
}

/// <summary>
/// Input model for table description
/// </summary>
public class TableDescriptionInput
{
    public string TableName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

/// <summary>
/// Input model for column description
/// </summary>
public class ColumnDescriptionInput
{
    public string TableName { get; set; } = string.Empty;
    public string ColumnName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

/// <summary>
/// Input model for measure description
/// </summary>
public class MeasureDescriptionInput
{
    public string TableName { get; set; } = string.Empty;
    public string MeasureName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}
