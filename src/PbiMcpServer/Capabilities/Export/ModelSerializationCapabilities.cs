using System.Text;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Documentation;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Export;

public static class ExportPathHelper
{
    private const string TmdlExportSubfolder = "tmdl_export";

    /// <summary>
    /// Returns the ABIS metafiles tmdl_export folder for the current workspace, or a
    /// LocalAppData fallback when workspace context is not available.
    /// </summary>
    public static string ResolveDefaultTmdlFolder(
        CurrentWorkspaceService? workspaceService,
        AutodocOutputDirectoryService? outputDirService)
    {
        var workspaceId = workspaceService?.TryGetCachedWorkspaceId();
        if (!string.IsNullOrWhiteSpace(workspaceId) && outputDirService != null)
        {
            var workspaceDir = outputDirService.GetOrCreateWorkspaceDirectory(workspaceId);
            var tmdlDir = Path.Combine(workspaceDir, TmdlExportSubfolder);
            Directory.CreateDirectory(tmdlDir);
            return tmdlDir;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var fallback = Path.Combine(localAppData, "PbiMcpServer", "exports");
        Directory.CreateDirectory(fallback);
        return fallback;
    }

    public static string EnsureDefaultPath(string? providedPath, string fileName,
        CurrentWorkspaceService? workspaceService = null,
        AutodocOutputDirectoryService? outputDirService = null)
    {
        if (!string.IsNullOrWhiteSpace(providedPath))
            return providedPath;

        var folder = ResolveDefaultTmdlFolder(workspaceService, outputDirService);
        return Path.Combine(folder, fileName);
    }

    public static string EnsureDefaultFolder(string? providedFolder,
        CurrentWorkspaceService? workspaceService = null,
        AutodocOutputDirectoryService? outputDirService = null)
    {
        if (!string.IsNullOrWhiteSpace(providedFolder))
        {
            Directory.CreateDirectory(providedFolder);
            return providedFolder;
        }

        return ResolveDefaultTmdlFolder(workspaceService, outputDirService);
    }
}

public class ModelExportTmdl : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly ModelBimSerializationService _bimSerialization;
    private readonly CurrentWorkspaceService? _workspaceService;
    private readonly AutodocOutputDirectoryService? _outputDirService;
    private readonly FileLogger? _logger;
    public string Name => "model.exportTmdl";

    public ModelExportTmdl(
        IModelOperations modelOperations,
        ModelBimSerializationService bimSerialization,
        CurrentWorkspaceService? workspaceService = null,
        AutodocOutputDirectoryService? outputDirService = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _bimSerialization = bimSerialization;
        _workspaceService = workspaceService;
        _outputDirService = outputDirService;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var scope = parameters?.TryGetProperty("scope", out var scopeElement) == true
            ? scopeElement.GetString() ?? "database"
            : "database";
        var target = parameters?.TryGetProperty("target", out var targetElement) == true
            ? targetElement.GetString()
            : null;
        var path = parameters?.TryGetProperty("filePath", out var pathElement) == true
            ? pathElement.GetString()
            : null;
        var exportPath = ExportPathHelper.EnsureDefaultPath(
            path,
            $"model-{DateTime.UtcNow:yyyyMMdd-HHmmss}.tmdl.json",
            _workspaceService,
            _outputDirService);

        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();

        if (scope.Equals("database", StringComparison.OrdinalIgnoreCase))
        {
            var bim = await _bimSerialization.SerializeModelToAbisBimAsync(model, cancellationToken);
            await File.WriteAllTextAsync(exportPath, bim.RootElement.GetRawText(), Encoding.UTF8, cancellationToken);
            return new { success = true, scope = "database", filePath = exportPath };
        }

        object? payload = null;
        var normalizedScope = scope.ToLowerInvariant();
        if (normalizedScope == "table")
        {
            payload = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                .FirstOrDefault(t => string.Equals(t.Name, target, StringComparison.OrdinalIgnoreCase));
        }
        else if (normalizedScope == "measure")
        {
            var dotIndex = target?.IndexOf('.') ?? -1;
            if (dotIndex > 0 && target != null)
            {
                var tableName = target[..dotIndex];
                var measureName = target[(dotIndex + 1)..];
                payload = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                    .Where(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(t => t.Measures.Cast<Microsoft.AnalysisServices.Tabular.Measure>())
                    .FirstOrDefault(m => string.Equals(m.Name, measureName, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                payload = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                    .SelectMany(t => t.Measures.Cast<Microsoft.AnalysisServices.Tabular.Measure>())
                    .FirstOrDefault(m => string.Equals(m.Name, target, StringComparison.OrdinalIgnoreCase));
            }
        }
        else if (normalizedScope == "column")
        {
            var dotIndex = target?.IndexOf('.') ?? -1;
            if (dotIndex > 0 && target != null)
            {
                var tableName = target[..dotIndex];
                var columnName = target[(dotIndex + 1)..];
                payload = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                    .Where(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(t => t.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>())
                    .FirstOrDefault(c => string.Equals(c.Name, columnName, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                payload = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                    .SelectMany(t => t.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>())
                    .FirstOrDefault(c => string.Equals(c.Name, target, StringComparison.OrdinalIgnoreCase));
            }
        }
        else if (normalizedScope == "relationship")
        {
            payload = model.Relationships.Cast<SingleColumnRelationship>()
                .FirstOrDefault(r => string.Equals(r.Name, target, StringComparison.OrdinalIgnoreCase));
        }

        if (payload == null)
            throw new InvalidOperationException($"Target '{target}' not found for scope '{scope}'");

        var json = System.Text.Json.JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(exportPath, json, Encoding.UTF8, cancellationToken);
        if (_logger != null)
            await _logger.LogInfoAsync($"export_tmdl wrote '{scope}' payload to {exportPath}", cancellationToken);
        return new { success = true, scope, target, filePath = exportPath };
    }
}

public class ModelExportTmsl : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.exportTmsl";

    public ModelExportTmsl(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var operation = parameters?.TryGetProperty("operation", out var opElement) == true
            ? opElement.GetString() ?? "CreateOrReplace"
            : "CreateOrReplace";
        var path = parameters?.TryGetProperty("filePath", out var pathElement) == true
            ? pathElement.GetString()
            : null;
        var exportPath = ExportPathHelper.EnsureDefaultPath(path, $"model-{DateTime.UtcNow:yyyyMMdd-HHmmss}.tmsl.json");

        _modelOperations.EnsureConnected();
        var server = _modelOperations.GetServer();
        var database = server.Databases.Cast<Database>().FirstOrDefault();
        if (database == null)
            throw new InvalidOperationException("No connected database found");

        string script;
        if (operation.Equals("CreateOrReplace", StringComparison.OrdinalIgnoreCase))
        {
            script = JsonScripter.ScriptCreateOrReplace(database);
        }
        else if (operation.Equals("Alter", StringComparison.OrdinalIgnoreCase))
        {
            script = JsonScripter.ScriptAlter(database);
        }
        else
        {
            throw new InvalidOperationException($"Unsupported TMSL operation '{operation}'");
        }

        await File.WriteAllTextAsync(exportPath, script, Encoding.UTF8, cancellationToken);
        return new { success = true, operation, filePath = exportPath };
    }
}

public class ModelExportTmdlFolder : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly CurrentWorkspaceService? _workspaceService;
    private readonly AutodocOutputDirectoryService? _outputDirService;
    public string Name => "model.exportTmdlFolder";

    public ModelExportTmdlFolder(
        IModelOperations modelOperations,
        CurrentWorkspaceService? workspaceService = null,
        AutodocOutputDirectoryService? outputDirService = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _workspaceService = workspaceService;
        _outputDirService = outputDirService;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var folderPath = parameters?.TryGetProperty("folderPath", out var folderElement) == true
            ? folderElement.GetString()
            : null;
        var resolved = ExportPathHelper.EnsureDefaultFolder(folderPath, _workspaceService, _outputDirService);
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();

        TmdlSerializer.SerializeModelToFolder(model, resolved);
        object result = new { success = true, folderPath = resolved };
        return Task.FromResult<object?>(result);
    }
}

public class ModelImportTmdlFolder : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.importTmdlFolder";

    public ModelImportTmdlFolder(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("folderPath", out var folderElement))
            throw new ArgumentException("folderPath is required");
        var folderPath = folderElement.GetString();
        if (string.IsNullOrWhiteSpace(folderPath))
            throw new ArgumentException("folderPath is required");
        if (!Directory.Exists(folderPath))
            throw new InvalidOperationException($"Folder does not exist: {folderPath}");

        _modelOperations.EnsureConnected();
        var importedModel = TmdlSerializer.DeserializeModelFromFolder(folderPath);
        var model = _modelOperations.GetModel();

        // TOM objects are owned by their parent collection — you cannot move them
        // between models via Add(). Instead, update live objects in-place.
        var tablesUpdated = 0;
        var measuresUpdated = 0;

        foreach (var importedTable in importedModel.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>())
        {
            var liveTable = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                .FirstOrDefault(t => string.Equals(t.Name, importedTable.Name, StringComparison.OrdinalIgnoreCase));

            if (liveTable == null)
                continue;

            // Apply M expression from each matching partition by index
            var importedPartitions = importedTable.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>().ToList();
            var livePartitions = liveTable.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>().ToList();
            for (var i = 0; i < Math.Min(importedPartitions.Count, livePartitions.Count); i++)
            {
                if (importedPartitions[i].Source is MPartitionSource importedSrc &&
                    livePartitions[i].Source is MPartitionSource liveSrc)
                {
                    liveSrc.Expression = importedSrc.Expression;
                }
            }

            // Apply measure expression / format / description in-place
            foreach (var importedMeasure in importedTable.Measures.Cast<Microsoft.AnalysisServices.Tabular.Measure>())
            {
                var liveMeasure = liveTable.Measures.Cast<Microsoft.AnalysisServices.Tabular.Measure>()
                    .FirstOrDefault(m => string.Equals(m.Name, importedMeasure.Name, StringComparison.OrdinalIgnoreCase));

                if (liveMeasure == null)
                    continue;

                liveMeasure.Expression = importedMeasure.Expression;
                if (importedMeasure.FormatString != null)
                    liveMeasure.FormatString = importedMeasure.FormatString;
                if (importedMeasure.Description != null)
                    liveMeasure.Description = importedMeasure.Description;
                measuresUpdated++;
            }

            tablesUpdated++;
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        _modelOperations.RefreshModel();

        return new
        {
            success = true,
            folderPath,
            tablesUpdated,
            measuresUpdated,
            message = "TMDL folder applied to connected model (existing objects updated in-place)"
        };
    }
}
