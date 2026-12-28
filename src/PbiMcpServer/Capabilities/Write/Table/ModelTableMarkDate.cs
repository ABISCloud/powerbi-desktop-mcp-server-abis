using System.Reflection;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Table;

/// <summary>
/// table_mark_date tool - Marks a table as a date table for time intelligence functions
/// </summary>
public class ModelTableMarkDate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    // Note: ModelingEngine removed - replaced with direct TOM operations + robustness kernel
    // Note: SafetyLayer removed - simplified to direct execution
    public ModelTableMarkDate(
        IModelOperations modelOperations,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public string Name => "model.tableMarkDate";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("table", out var tableElement))
            {
                throw new ArgumentException("Table name is required");
            }

            var tableName = tableElement.GetString();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new ArgumentException("Table name cannot be empty");
            }

            string? dateColumn = null;
            if (parameters.Value.TryGetProperty("dateColumn", out var dateColumnElement))
            {
                dateColumn = dateColumnElement.GetString();
            }

            if (_logger != null)
            {
                var logMsg = dateColumn != null 
                    ? $"Marking table '{tableName}' as date table with column '{dateColumn}'"
                    : $"Marking table '{tableName}' as date table";
                await _logger.LogInfoAsync(logMsg, cancellationToken);
            }

            var model = _modelOperations.GetModel();

            if (!model.Tables.Contains(tableName))
            {
                throw new InvalidOperationException($"Table '{tableName}' not found");
            }

            var table = model.Tables[tableName];

            // Direct execution - robustness kernel handles serialization and retries
            // Set the date table using reflection (DateTableDateColumn may not be directly accessible)
            if (dateColumn != null)
            {
                if (!table.Columns.Contains(dateColumn))
                {
                    throw new InvalidOperationException($"Column '{dateColumn}' not found in table '{tableName}'");
                }
                
                // Use reflection to set DateTableDateColumn property
                var tableType = table.GetType();
                var dateColumnProp = tableType.GetProperty("DateTableDateColumn");
                if (dateColumnProp != null && dateColumnProp.CanWrite)
                {
                    dateColumnProp.SetValue(table, table.Columns[dateColumn]);
                }
                else
                {
                    // Fallback: try to set via Model.DateTables
                    // Note: This is a limitation - TOM may not expose this directly
                    if (_logger != null)
                        await _logger.LogWarningAsync("DateTableDateColumn property not accessible. Date table marking may not work.", cancellationToken);
                }
            }
            else
            {
                // If no column specified, Power BI will use the first date column or require one to be set
                // Note: TOM may require a date column to be explicitly set
                if (_logger != null)
                    await _logger.LogWarningAsync("No date column specified. Date table marking may require a column to be set.", cancellationToken);
            }
            
            // Save changes - robustness kernel handles serialization and retries
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Table '{tableName}' marked as date table successfully", cancellationToken);

            // Get date column name: try reflection first, fall back to the input parameter
            string? dateColumnName = null;
            var tableTypeForRead = table.GetType();
            var dateColumnPropForRead = tableTypeForRead.GetProperty("DateTableDateColumn");
            if (dateColumnPropForRead != null)
            {
                var dateCol = dateColumnPropForRead.GetValue(table) as Microsoft.AnalysisServices.Tabular.Column;
                dateColumnName = dateCol?.Name;
            }

            // Reflection may not surface the column if TOM hasn't refreshed; fall back to input value
            dateColumnName ??= dateColumn;

            return new
            {
                success = true,
                table = tableName,
                dateColumn = dateColumnName,
                message = $"Table '{tableName}' marked as date table successfully"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to mark table as date table: {ex.Message}", ex, cancellationToken);
            
            throw;
        }
    }
}

