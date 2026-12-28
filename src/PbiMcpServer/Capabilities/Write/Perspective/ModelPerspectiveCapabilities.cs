using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Perspective;

public class ModelPerspectiveList : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.perspectiveList";

    public ModelPerspectiveList(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var perspectives = model.Perspectives.Cast<Microsoft.AnalysisServices.Tabular.Perspective>()
            .Select(p => new
            {
                name = p.Name,
                description = p.Description,
                tables = p.PerspectiveTables.Cast<PerspectiveTable>().Select(pt => pt.Name).ToList()
            }).ToList();
        return Task.FromResult<object?>(new { success = true, count = perspectives.Count, perspectives });
    }
}

public class ModelPerspectiveCreate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.perspectiveCreate";

    public ModelPerspectiveCreate(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("name", out var nameElement))
            throw new ArgumentException("name is required");
        var name = nameElement.GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (model.Perspectives.Contains(name))
            throw new InvalidOperationException($"Perspective '{name}' already exists");

        var perspective = new Microsoft.AnalysisServices.Tabular.Perspective { Name = name };
        if (parameters.Value.TryGetProperty("description", out var descElement))
            perspective.Description = descElement.GetString();
        model.Perspectives.Add(perspective);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, name };
    }
}

public class ModelPerspectiveDelete : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.perspectiveDelete";

    public ModelPerspectiveDelete(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("name", out var nameElement))
            throw new ArgumentException("name is required");
        var name = nameElement.GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Perspectives.Contains(name))
            throw new InvalidOperationException($"Perspective '{name}' not found");
        model.Perspectives.Remove(name);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, name };
    }
}

public class ModelPerspectiveUpdate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.perspectiveUpdate";

    public ModelPerspectiveUpdate(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("name", out var nameElement))
            throw new ArgumentException("name is required");
        var name = nameElement.GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Perspectives.Contains(name))
            throw new InvalidOperationException($"Perspective '{name}' not found");
        var perspective = model.Perspectives[name];
        if (parameters.Value.TryGetProperty("properties", out var props))
        {
            if (props.TryGetProperty("description", out var descElement))
                perspective.Description = descElement.GetString();
            if (props.TryGetProperty("name", out var newName) && !string.IsNullOrWhiteSpace(newName.GetString()))
                perspective.Name = newName.GetString()!;
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, name = perspective.Name };
    }
}

public class ModelPerspectiveAddMembers : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.perspectiveAddMembers";

    public ModelPerspectiveAddMembers(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        return await UpdateMembersAsync(parameters, true, cancellationToken);
    }

    private async Task<object?> UpdateMembersAsync(JsonElement? parameters, bool add, CancellationToken cancellationToken)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("perspective", out var perspectiveElement))
            throw new ArgumentException("perspective is required");
        var perspectiveName = perspectiveElement.GetString();
        if (string.IsNullOrWhiteSpace(perspectiveName))
            throw new ArgumentException("perspective is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Perspectives.Contains(perspectiveName))
            throw new InvalidOperationException($"Perspective '{perspectiveName}' not found");
        var perspective = model.Perspectives[perspectiveName];

        var warnings = new List<string>();
        if (parameters.Value.TryGetProperty("tables", out var tablesElement) && tablesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var tableElement in tablesElement.EnumerateArray())
            {
                var tableName = ExtractTableName(tableElement, warnings);
                if (string.IsNullOrWhiteSpace(tableName) || !model.Tables.Contains(tableName))
                    continue;
                if (add)
                {
                    if (!perspective.PerspectiveTables.Contains(tableName))
                        perspective.PerspectiveTables.Add(new PerspectiveTable { Table = model.Tables[tableName] });
                }
                else if (perspective.PerspectiveTables.Contains(tableName))
                {
                    perspective.PerspectiveTables.Remove(tableName);
                }
            }
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, perspective = perspectiveName, operation = add ? "add" : "remove", warnings = warnings.Count > 0 ? warnings : null };
    }

    /// <summary>
    /// Accepts either a plain table-name string, or an object with a "table" property (e.g.
    /// { table, columns } for a caller expecting per-column granularity). Only whole-table membership is
    /// supported here -- any "columns" sub-selection is ignored, with a warning surfaced to the caller
    /// instead of throwing a raw JsonException like `tableElement.GetString()` did on any non-string item
    /// (see MCP_LIVE_MODEL_AUDIT.md, finding M3).
    /// </summary>
    internal static string? ExtractTableName(JsonElement tableElement, List<string> warnings)
    {
        if (tableElement.ValueKind == JsonValueKind.String)
            return tableElement.GetString();

        if (tableElement.ValueKind == JsonValueKind.Object && tableElement.TryGetProperty("table", out var tableProp)
            && tableProp.ValueKind == JsonValueKind.String)
        {
            var name = tableProp.GetString();
            if (tableElement.TryGetProperty("columns", out var columnsProp) && columnsProp.ValueKind == JsonValueKind.Array && columnsProp.GetArrayLength() > 0)
            {
                warnings.Add($"Per-column perspective membership is not supported; added whole table '{name}' instead of the requested columns.");
            }
            return name;
        }

        warnings.Add($"Skipped a 'tables' entry of unsupported shape ({tableElement.ValueKind}); expected a table-name string.");
        return null;
    }
}

public class ModelPerspectiveRemoveMembers : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.perspectiveRemoveMembers";

    public ModelPerspectiveRemoveMembers(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("perspective", out var perspectiveElement))
            throw new ArgumentException("perspective is required");
        var perspectiveName = perspectiveElement.GetString();
        if (string.IsNullOrWhiteSpace(perspectiveName))
            throw new ArgumentException("perspective is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Perspectives.Contains(perspectiveName))
            throw new InvalidOperationException($"Perspective '{perspectiveName}' not found");
        var perspective = model.Perspectives[perspectiveName];

        var warnings = new List<string>();
        if (parameters.Value.TryGetProperty("tables", out var tablesElement) && tablesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var tableElement in tablesElement.EnumerateArray())
            {
                var tableName = ModelPerspectiveAddMembers.ExtractTableName(tableElement, warnings);
                if (!string.IsNullOrWhiteSpace(tableName) && perspective.PerspectiveTables.Contains(tableName))
                    perspective.PerspectiveTables.Remove(tableName);
            }
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, perspective = perspectiveName, operation = "remove", warnings = warnings.Count > 0 ? warnings : null };
    }
}
