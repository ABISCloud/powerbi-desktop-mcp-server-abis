using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Measure;

public class ModelMeasureMove : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    public string Name => "model.measureMove";

    public ModelMeasureMove(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("Parameters are required");

        var name = parameters.Value.GetProperty("name").GetString();
        var fromTable = parameters.Value.GetProperty("fromTable").GetString();
        var toTable = parameters.Value.GetProperty("toTable").GetString();

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(fromTable) || string.IsNullOrWhiteSpace(toTable))
            throw new ArgumentException("name, fromTable, and toTable are required");

        _modelOperations.RefreshModel();
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();

        if (!model.Tables.Contains(fromTable))
            throw new InvalidOperationException($"Source table '{fromTable}' not found");
        if (!model.Tables.Contains(toTable))
            throw new InvalidOperationException($"Target table '{toTable}' not found");

        var sourceTable = model.Tables[fromTable];
        var targetTable = model.Tables[toTable];

        if (!sourceTable.Measures.Contains(name))
            throw new InvalidOperationException($"Measure '{name}' not found in table '{fromTable}'");
        if (targetTable.Measures.Contains(name))
            throw new InvalidOperationException($"Measure '{name}' already exists in table '{toTable}'");

        var sourceMeasure = sourceTable.Measures[name];
        var movedMeasure = new Microsoft.AnalysisServices.Tabular.Measure
        {
            Name = sourceMeasure.Name,
            Expression = sourceMeasure.Expression,
            Description = sourceMeasure.Description,
            DisplayFolder = sourceMeasure.DisplayFolder,
            FormatString = sourceMeasure.FormatString,
            IsHidden = sourceMeasure.IsHidden
        };

        targetTable.Measures.Add(movedMeasure);
        sourceTable.Measures.Remove(name);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        _modelOperations.RefreshModel();

        if (_logger != null)
            await _logger.LogInfoAsync($"Moved measure '{name}' from '{fromTable}' to '{toTable}'", cancellationToken);

        return new
        {
            success = true,
            measure = name,
            fromTable,
            toTable,
            message = $"Measure '{name}' moved successfully"
        };
    }
}
