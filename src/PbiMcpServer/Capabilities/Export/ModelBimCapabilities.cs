using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Export;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Export;

/// <summary>
/// Converts a model saved as TMDL into model.bim. Works on the project files alone: Power BI Desktop does
/// not have to be open, and the project is not changed.
/// </summary>
public sealed class ModelTmdlToBim : IModelIndependentCapability
{
    private readonly FileLogger? _logger;

    public ModelTmdlToBim(FileLogger? logger = null) => _logger = logger;

    public string Name => "model.tmdlToBim";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var modelPath = BimExport.ReadString(parameters, "modelPath");
        if (modelPath == null)
        {
            return BimExport.Error(
                "MODEL_PATH_REQUIRED", "modelPath is required: the .pbip file, the <Name>.SemanticModel folder or a folder with .tmdl files.");
        }

        return await BimExport.RunAsync(async () =>
        {
            var source = ModelBimFile.LocateTmdl(modelPath);
            var target = BimExport.ResolvePath(parameters, source.ProjectFolder);
            var database = ModelBimFile.ReadTmdl(source);
            return await BimExport.WriteAsync(database, target, source.Folder, _logger, cancellationToken);
        }, _logger, cancellationToken);
    }
}

/// <summary>Saves the model that is open in Power BI Desktop as model.bim. Also works for a .pbix, which has no model files.</summary>
public sealed class ModelExportBim : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    public ModelExportBim(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public string Name => "model.exportBim";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var database = _modelOperations.GetServer().Databases.Cast<Database>().FirstOrDefault()
            ?? throw new InvalidOperationException("No connected database found");

        return await BimExport.RunAsync(
            () => BimExport.WriteAsync(database, BimExport.ResolvePath(parameters, database.Name), "Power BI Desktop", _logger, cancellationToken),
            _logger, cancellationToken);
    }
}

internal static class BimExport
{
    public static string ResolvePath(JsonElement? parameters, string source)
        => ConvertedFile.ResolvePath(ReadString(parameters, "outputPath"), source, ModelBimFile.FileName, ModelBimFile.IsModelBim);

    public static async Task<object?> WriteAsync(
        Database database, string target, string source, FileLogger? logger, CancellationToken cancellationToken)
    {
        await ConvertedFile.WriteAsync(target, ModelBimFile.Serialize(database), cancellationToken);
        if (logger != null) await logger.LogInfoAsync($"Wrote {target} from {source}", cancellationToken);
        return new
        {
            success = true,
            source,
            outputPath = target,
            compatibilityLevel = database.CompatibilityLevel,
            stats = ModelBimFile.Counts(database.Model),
            warnings = ModelBimFile.Warnings(database.Model)
        };
    }

    public static async Task<object?> RunAsync(Func<Task<object?>> action, FileLogger? logger, CancellationToken cancellationToken)
    {
        try
        {
            return await action();
        }
        catch (ModelSourceException ex)
        {
            return Error(ex.Code, ex.Message);
        }
        catch (OutputPathException ex)
        {
            return Error(ex.Code, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (logger != null) await logger.LogErrorAsync($"model.bim export failed: {ex.Message}", ex, cancellationToken);
            return Error("CONVERSION_FAILED", ex.Message);
        }
    }

    public static object Error(string code, string message) => new { success = false, errorCode = code, error = message };

    public static string? ReadString(JsonElement? parameters, string key)
        => parameters is { ValueKind: JsonValueKind.Object } input && input.TryGetProperty(key, out var value) &&
           value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;
}
