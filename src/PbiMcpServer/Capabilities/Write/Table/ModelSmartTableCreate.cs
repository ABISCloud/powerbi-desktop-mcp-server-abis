using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Table;

public class ModelSmartTableCreate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    public string Name => "model.smartTableCreate";

    public ModelSmartTableCreate(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("name is required");

        var name = parameters.Value.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");

        _modelOperations.RefreshModel();
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        if (model.Tables.Contains(name))
            throw new InvalidOperationException($"Table '{name}' already exists");

        var table = new Microsoft.AnalysisServices.Tabular.Table { Name = name };
        if (parameters.Value.TryGetProperty("description", out var descriptionElement))
            table.Description = descriptionElement.GetString();
        if (parameters.Value.TryGetProperty("isHidden", out var hiddenElement) && hiddenElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            table.IsHidden = hiddenElement.GetBoolean();

        if (parameters.Value.TryGetProperty("daxExpression", out var expressionElement))
        {
            table.Partitions.Add(new Microsoft.AnalysisServices.Tabular.Partition
            {
                Name = name,
                Source = new CalculatedPartitionSource
                {
                    Expression = expressionElement.GetString() ?? string.Empty
                }
            });
        }
        else if (parameters.Value.TryGetProperty("mExpression", out var mExpressionElement))
        {
            table.Partitions.Add(new Microsoft.AnalysisServices.Tabular.Partition
            {
                Name = name,
                Source = new MPartitionSource
                {
                    Expression = mExpressionElement.GetString() ?? string.Empty
                }
            });
        }

        model.Tables.Add(table);

        if (parameters.Value.TryGetProperty("columns", out var columnsElement) && columnsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var columnElement in columnsElement.EnumerateArray())
            {
                var columnName = columnElement.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (string.IsNullOrWhiteSpace(columnName))
                    continue;

                var dataType = columnElement.TryGetProperty("dataType", out var dt) ? dt.GetString() : "String";
                var parsedDataType = Enum.TryParse<DataType>(dataType, true, out var parsed) ? parsed : DataType.String;
                var column = new DataColumn
                {
                    Name = columnName,
                    DataType = parsedDataType,
                    Description = columnElement.TryGetProperty("description", out var cd) ? cd.GetString() : null,
                    IsHidden = columnElement.TryGetProperty("isHidden", out var ch) && ch.ValueKind == JsonValueKind.True
                };
                table.Columns.Add(column);
            }
        }

        if (parameters.Value.TryGetProperty("measures", out var measuresElement) && measuresElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var measureElement in measuresElement.EnumerateArray())
            {
                var measureName = measureElement.TryGetProperty("name", out var n) ? n.GetString() : null;
                var expression = measureElement.TryGetProperty("expression", out var e) ? e.GetString() : null;
                if (string.IsNullOrWhiteSpace(measureName) || string.IsNullOrWhiteSpace(expression))
                    continue;

                table.Measures.Add(new Microsoft.AnalysisServices.Tabular.Measure
                {
                    Name = measureName,
                    Expression = expression,
                    FormatString = measureElement.TryGetProperty("formatString", out var fs) ? fs.GetString() : null,
                    DisplayFolder = measureElement.TryGetProperty("displayFolder", out var df) ? df.GetString() : null
                });
            }
        }

        if (parameters.Value.TryGetProperty("relationships", out var relationshipsElement) && relationshipsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var relationshipElement in relationshipsElement.EnumerateArray())
            {
                var fromColumn = relationshipElement.TryGetProperty("fromColumn", out var fc) ? fc.GetString() : null;
                var toTable = relationshipElement.TryGetProperty("toTable", out var tt) ? tt.GetString() : null;
                var toColumn = relationshipElement.TryGetProperty("toColumn", out var tc) ? tc.GetString() : null;
                if (string.IsNullOrWhiteSpace(fromColumn) || string.IsNullOrWhiteSpace(toTable) || string.IsNullOrWhiteSpace(toColumn))
                    continue;
                if (!table.Columns.Contains(fromColumn))
                    throw new InvalidOperationException($"Relationship source column '{fromColumn}' not found in table '{name}'");
                if (!model.Tables.Contains(toTable) || !model.Tables[toTable].Columns.Contains(toColumn))
                    throw new InvalidOperationException($"Relationship target '{toTable}[{toColumn}]' not found");

                model.Relationships.Add(new SingleColumnRelationship
                {
                    FromColumn = table.Columns[fromColumn],
                    ToColumn = model.Tables[toTable].Columns[toColumn],
                    IsActive = true
                });
            }
        }

        if (parameters.Value.TryGetProperty("markAsDateTable", out var markElement) &&
            markElement.ValueKind == JsonValueKind.Object &&
            markElement.TryGetProperty("dateColumn", out var dateColumnElement))
        {
            var dateColumn = dateColumnElement.GetString();
            if (!string.IsNullOrWhiteSpace(dateColumn) && table.Columns.Contains(dateColumn))
            {
                table.DataCategory = "Time";
                table.Columns[dateColumn].DataType = DataType.DateTime;
            }
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        if (_logger != null)
            await _logger.LogInfoAsync($"smart_table_create created table '{name}'", cancellationToken);
        return new { success = true, table = name, message = "Smart table create completed" };
    }
}
