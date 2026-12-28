using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Batch;

public class ModelBatchWrite : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    public string Name => "model.batchWrite";

    public ModelBatchWrite(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("operations", out var operationsElement) || operationsElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("operations array is required");

        var useTransaction = ReadBool(parameters.Value, "useTransaction", true);
        var continueOnError = ReadBool(parameters.Value, "continueOnError", false);

        _modelOperations.RefreshModel();
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();

        var results = new List<object>();
        var hasFailures = false;

        var index = 0;
        foreach (var operation in operationsElement.EnumerateArray())
        {
            try
            {
                var type = operation.GetProperty("type").GetString()?.Trim().ToLowerInvariant();
                var action = operation.GetProperty("action").GetString()?.Trim().ToLowerInvariant();
                var opParams = operation.GetProperty("params");

                ExecuteOperation(model, type, action, opParams);
                results.Add(new { index, type, action, success = true, error = (string?)null });
            }
            catch (Exception ex)
            {
                hasFailures = true;
                results.Add(new { index, success = false, error = ex.Message });

                if (!continueOnError)
                    break;
            }

            index++;
        }

        if (!hasFailures || continueOnError)
        {
            if (useTransaction && (!hasFailures || continueOnError))
                await _modelOperations.SaveChangesAsync(cancellationToken);
        }

        if (_logger != null)
            await _logger.LogInfoAsync($"batch_write completed. ops={index + 1}, failures={hasFailures}", cancellationToken);

        return new
        {
            success = !hasFailures,
            useTransaction,
            continueOnError,
            operationCount = index + 1,
            hasFailures,
            results
        };
    }

    private static bool ReadBool(JsonElement obj, string property, bool fallback)
    {
        if (!obj.TryGetProperty(property, out var value))
            return fallback;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => fallback
        };
    }

    private static void ExecuteOperation(Model model, string? type, string? action, JsonElement parameters)
    {
        switch ((type, action))
        {
            case ("table", "create"):
                CreateTable(model, parameters);
                return;
            case ("table", "update"):
                UpdateTable(model, parameters);
                return;
            case ("table", "delete"):
                DeleteTable(model, parameters);
                return;
            case ("table", "rename"):
                RenameTable(model, parameters);
                return;
            case ("column", "create"):
                CreateColumn(model, parameters);
                return;
            case ("column", "update"):
                UpdateColumn(model, parameters);
                return;
            case ("column", "delete"):
                DeleteColumn(model, parameters);
                return;
            case ("column", "rename"):
                RenameColumn(model, parameters);
                return;
            case ("measure", "create"):
                CreateMeasure(model, parameters);
                return;
            case ("measure", "update"):
                UpdateMeasure(model, parameters);
                return;
            case ("measure", "delete"):
                DeleteMeasure(model, parameters);
                return;
            case ("measure", "rename"):
                RenameMeasure(model, parameters);
                return;
            case ("measure", "move"):
                MoveMeasure(model, parameters);
                return;
            case ("relationship", "create"):
                CreateRelationship(model, parameters);
                return;
            case ("relationship", "update"):
                UpdateRelationship(model, parameters);
                return;
            case ("relationship", "delete"):
                DeleteRelationship(model, parameters);
                return;
            default:
                throw new InvalidOperationException($"Unsupported operation type/action: {type}/{action}");
        }
    }

    private static void CreateTable(Model model, JsonElement parameters)
    {
        var name = parameters.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("table.name is required");
        if (model.Tables.Contains(name))
            throw new InvalidOperationException($"Table '{name}' already exists");

        var table = new Microsoft.AnalysisServices.Tabular.Table { Name = name };
        if (parameters.TryGetProperty("description", out var desc))
            table.Description = desc.GetString();

        model.Tables.Add(table);
    }

    private static void UpdateTable(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");

        var table = model.Tables[tableName];
        if (parameters.TryGetProperty("properties", out var props))
        {
            if (props.TryGetProperty("description", out var desc))
                table.Description = desc.GetString();
            if (props.TryGetProperty("isHidden", out var hidden) && hidden.ValueKind is JsonValueKind.True or JsonValueKind.False)
                table.IsHidden = hidden.GetBoolean();
            if (props.TryGetProperty("name", out var name) && !string.IsNullOrWhiteSpace(name.GetString()))
                table.Name = name.GetString()!;
        }
    }

    private static void DeleteTable(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        model.Tables.Remove(tableName);
    }

    private static void RenameTable(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var newName = parameters.GetProperty("newName").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(newName))
            throw new ArgumentException("table and newName are required");
        if (!model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        model.Tables[tableName].Name = newName;
    }

    private static void CreateColumn(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var name = parameters.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("column.name is required");

        var table = model.Tables[tableName];
        if (table.Columns.Contains(name))
            throw new InvalidOperationException($"Column '{name}' already exists in '{tableName}'");

        var column = new DataColumn
        {
            Name = name,
            DataType = DataType.String
        };
        table.Columns.Add(column);
    }

    private static void UpdateColumn(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var columnName = parameters.GetProperty("column").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (string.IsNullOrWhiteSpace(columnName) || !table.Columns.Contains(columnName))
            throw new InvalidOperationException($"Column '{columnName}' not found in '{tableName}'");

        var column = table.Columns[columnName];
        if (parameters.TryGetProperty("properties", out var props))
        {
            if (props.TryGetProperty("description", out var desc))
                column.Description = desc.GetString();
            if (props.TryGetProperty("isHidden", out var hidden) && hidden.ValueKind is JsonValueKind.True or JsonValueKind.False)
                column.IsHidden = hidden.GetBoolean();
        }
    }

    private static void DeleteColumn(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var columnName = parameters.GetProperty("column").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (string.IsNullOrWhiteSpace(columnName) || !table.Columns.Contains(columnName))
            throw new InvalidOperationException($"Column '{columnName}' not found in '{tableName}'");
        table.Columns.Remove(columnName);
    }

    private static void RenameColumn(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var columnName = parameters.GetProperty("column").GetString();
        var newName = parameters.GetProperty("newName").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (string.IsNullOrWhiteSpace(columnName) || !table.Columns.Contains(columnName))
            throw new InvalidOperationException($"Column '{columnName}' not found in '{tableName}'");
        if (string.IsNullOrWhiteSpace(newName))
            throw new ArgumentException("newName is required");
        table.Columns[columnName].Name = newName;
    }

    private static void CreateMeasure(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var name = parameters.GetProperty("name").GetString();
        var expression = parameters.GetProperty("expression").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(expression))
            throw new ArgumentException("measure name and expression are required");

        var table = model.Tables[tableName];
        if (table.Measures.Contains(name))
            throw new InvalidOperationException($"Measure '{name}' already exists in '{tableName}'");
        table.Measures.Add(new Microsoft.AnalysisServices.Tabular.Measure { Name = name, Expression = expression });
    }

    private static void UpdateMeasure(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var name = parameters.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (string.IsNullOrWhiteSpace(name) || !table.Measures.Contains(name))
            throw new InvalidOperationException($"Measure '{name}' not found in '{tableName}'");

        var measure = table.Measures[name];
        if (parameters.TryGetProperty("properties", out var props))
        {
            if (props.TryGetProperty("expression", out var expr) && !string.IsNullOrWhiteSpace(expr.GetString()))
                measure.Expression = expr.GetString()!;
            if (props.TryGetProperty("description", out var desc))
                measure.Description = desc.GetString();
        }
    }

    private static void DeleteMeasure(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var name = parameters.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (string.IsNullOrWhiteSpace(name) || !table.Measures.Contains(name))
            throw new InvalidOperationException($"Measure '{name}' not found in '{tableName}'");
        table.Measures.Remove(name);
    }

    private static void RenameMeasure(Model model, JsonElement parameters)
    {
        var tableName = parameters.GetProperty("table").GetString();
        var name = parameters.GetProperty("name").GetString();
        var newName = parameters.GetProperty("newName").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (string.IsNullOrWhiteSpace(name) || !table.Measures.Contains(name))
            throw new InvalidOperationException($"Measure '{name}' not found in '{tableName}'");
        if (string.IsNullOrWhiteSpace(newName))
            throw new ArgumentException("newName is required");
        table.Measures[name].Name = newName;
    }

    private static void MoveMeasure(Model model, JsonElement parameters)
    {
        var name = parameters.GetProperty("name").GetString();
        var fromTable = parameters.GetProperty("fromTable").GetString();
        var toTable = parameters.GetProperty("toTable").GetString();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(fromTable) || string.IsNullOrWhiteSpace(toTable))
            throw new ArgumentException("name, fromTable, toTable are required");
        if (!model.Tables.Contains(fromTable))
            throw new InvalidOperationException($"Source table '{fromTable}' not found");
        if (!model.Tables.Contains(toTable))
            throw new InvalidOperationException($"Target table '{toTable}' not found");
        var sourceTable = model.Tables[fromTable];
        var targetTable = model.Tables[toTable];
        if (!sourceTable.Measures.Contains(name))
            throw new InvalidOperationException($"Measure '{name}' not found in '{fromTable}'");
        if (targetTable.Measures.Contains(name))
            throw new InvalidOperationException($"Measure '{name}' already exists in '{toTable}'");

        var existing = sourceTable.Measures[name];
        var clone = new Microsoft.AnalysisServices.Tabular.Measure
        {
            Name = existing.Name,
            Expression = existing.Expression,
            Description = existing.Description,
            DisplayFolder = existing.DisplayFolder,
            FormatString = existing.FormatString,
            IsHidden = existing.IsHidden
        };

        targetTable.Measures.Add(clone);
        sourceTable.Measures.Remove(name);
    }

    private static void CreateRelationship(Model model, JsonElement parameters)
    {
        var fromTable = parameters.GetProperty("fromTable").GetString();
        var fromColumn = parameters.GetProperty("fromColumn").GetString();
        var toTable = parameters.GetProperty("toTable").GetString();
        var toColumn = parameters.GetProperty("toColumn").GetString();
        if (string.IsNullOrWhiteSpace(fromTable) || string.IsNullOrWhiteSpace(fromColumn) || string.IsNullOrWhiteSpace(toTable) || string.IsNullOrWhiteSpace(toColumn))
            throw new ArgumentException("fromTable, fromColumn, toTable, toColumn are required");
        if (!model.Tables.Contains(fromTable) || !model.Tables.Contains(toTable))
            throw new InvalidOperationException("Relationship tables not found");
        var ft = model.Tables[fromTable];
        var tt = model.Tables[toTable];
        if (!ft.Columns.Contains(fromColumn) || !tt.Columns.Contains(toColumn))
            throw new InvalidOperationException("Relationship columns not found");

        var rel = new SingleColumnRelationship
        {
            FromColumn = ft.Columns[fromColumn],
            ToColumn = tt.Columns[toColumn],
            IsActive = true
        };
        model.Relationships.Add(rel);
    }

    private static void UpdateRelationship(Model model, JsonElement parameters)
    {
        var name = parameters.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("relationship.name is required");
        var relationship = model.Relationships.Cast<SingleColumnRelationship>().FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if (relationship == null)
            throw new InvalidOperationException($"Relationship '{name}' not found");
        if (parameters.TryGetProperty("properties", out var props) &&
            props.TryGetProperty("isActive", out var active) &&
            active.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            relationship.IsActive = active.GetBoolean();
        }
    }

    private static void DeleteRelationship(Model model, JsonElement parameters)
    {
        var name = parameters.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("relationship.name is required");
        var relationship = model.Relationships.Cast<SingleColumnRelationship>().FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if (relationship == null)
            throw new InvalidOperationException($"Relationship '{name}' not found");
        model.Relationships.Remove(relationship);
    }
}
