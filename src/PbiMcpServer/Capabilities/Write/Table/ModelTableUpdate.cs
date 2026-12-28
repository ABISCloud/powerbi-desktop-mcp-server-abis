using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Table;

/// <summary>
/// table_update tool - Updates table properties
/// </summary>
public class ModelTableUpdate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    // Note: ModelingEngine removed - replaced with direct TOM operations + robustness kernel
    // Note: TableValidator removed - basic parameter validation inlined, rely on TOM for business rules
    // Note: SafetyLayer removed - simplified to direct execution
    public ModelTableUpdate(
        IModelOperations modelOperations,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public string Name => "model.tableUpdate";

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

            if (!parameters.Value.TryGetProperty("properties", out var propertiesElement))
            {
                throw new ArgumentException("Properties object is required");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Updating table: {tableName}", cancellationToken);

            var model = _modelOperations.GetModel();

            if (!model.Tables.Contains(tableName))
            {
                throw new InvalidOperationException($"Table '{tableName}' not found");
            }

            var table = model.Tables[tableName];
            var changes = new List<string>();

            // Direct execution - robustness kernel handles serialization and retries
            // Update name if provided
            if (propertiesElement.TryGetProperty("name", out var newNameElement))
            {
                var newName = newNameElement.GetString();
                if (!string.IsNullOrWhiteSpace(newName) && newName != tableName)
                {
                    // Basic parameter validation done - rely on TOM for business rule validation
                    if (model.Tables.Contains(newName))
                    {
                        throw new InvalidOperationException($"Table '{newName}' already exists");
                    }
                    table.Name = newName;
                    changes.Add($"name: '{tableName}' -> '{newName}'");
                }
            }

            // Update description if provided
            if (propertiesElement.TryGetProperty("description", out var descElement))
            {
                var description = descElement.ValueKind == JsonValueKind.Null 
                    ? null 
                    : descElement.GetString();
                table.Description = description;
                changes.Add($"description: updated");
            }

            // Note: Table.DisplayFolder is not available in TOM - this property doesn't exist for tables
            // Display folders are typically used for measures, not tables

            // Update isHidden if provided
            if (propertiesElement.TryGetProperty("isHidden", out var hiddenElement))
            {
                table.IsHidden = hiddenElement.GetBoolean();
                changes.Add($"isHidden: {table.IsHidden}");
            }

            if (changes.Count == 0)
            {
                throw new ArgumentException("No valid properties to update");
            }

            // Save changes - robustness kernel handles serialization and retries
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Table '{tableName}' updated successfully. Changes: {string.Join(", ", changes)}", cancellationToken);

            return new
            {
                success = true,
                table = new
                {
                    name = table.Name,
                    description = table.Description,
                    isHidden = table.IsHidden,
                    columnCount = table.Columns.Count,
                    measureCount = table.Measures.Count
                },
                changes = changes,
                message = $"Table '{table.Name}' updated successfully"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to update table: {ex.Message}", ex, cancellationToken);
            
            throw;
        }
    }
}

