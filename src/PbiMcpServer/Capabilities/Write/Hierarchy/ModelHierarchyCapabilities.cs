using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Hierarchy;

public class ModelHierarchyList : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.hierarchyList";

    public ModelHierarchyList(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var tableFilter = parameters?.TryGetProperty("table", out var tableElement) == true ? tableElement.GetString() : null;
        var hierarchies = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
            .Where(t => string.IsNullOrWhiteSpace(tableFilter) || string.Equals(t.Name, tableFilter, StringComparison.OrdinalIgnoreCase))
            .SelectMany(t => t.Hierarchies.Cast<Microsoft.AnalysisServices.Tabular.Hierarchy>().Select(h => new
            {
                table = t.Name,
                name = h.Name,
                levels = h.Levels.Cast<Level>().OrderBy(l => l.Ordinal).Select(l => new
                {
                    name = l.Name,
                    column = l.Column?.Name,
                    ordinal = l.Ordinal
                }).ToList()
            }))
            .ToList();

        return Task.FromResult<object?>(new { success = true, count = hierarchies.Count, hierarchies });
    }
}

public class ModelHierarchyCreate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.hierarchyCreate";

    public ModelHierarchyCreate(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("table, name, levels are required");
        var tableName = parameters.Value.GetProperty("table").GetString();
        var name = parameters.Value.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("table and name are required");
        if (!parameters.Value.TryGetProperty("levels", out var levelsElement) || levelsElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("levels array is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (table.Hierarchies.Contains(name))
            throw new InvalidOperationException($"Hierarchy '{name}' already exists in table '{tableName}'");

        var hierarchy = new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = name };
        table.Hierarchies.Add(hierarchy);
        foreach (var levelElement in levelsElement.EnumerateArray())
        {
            var levelName = levelElement.TryGetProperty("name", out var ln) ? ln.GetString() : null;
            var columnName = levelElement.TryGetProperty("column", out var cn) ? cn.GetString() : null;
            var ordinal = levelElement.TryGetProperty("ordinal", out var on) && on.ValueKind == JsonValueKind.Number ? on.GetInt32() : hierarchy.Levels.Count;

            if (string.IsNullOrWhiteSpace(levelName) || string.IsNullOrWhiteSpace(columnName))
                continue;
            if (!table.Columns.Contains(columnName))
                throw new InvalidOperationException($"Column '{columnName}' not found in table '{tableName}'");

            hierarchy.Levels.Add(new Level
            {
                Name = levelName,
                Column = table.Columns[columnName],
                Ordinal = ordinal
            });
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, table = tableName, name };
    }
}

public class ModelHierarchyUpdate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.hierarchyUpdate";

    public ModelHierarchyUpdate(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("table and name are required");
        var tableName = parameters.Value.GetProperty("table").GetString();
        var hierarchyName = parameters.Value.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(hierarchyName))
            throw new ArgumentException("table and name are required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (!table.Hierarchies.Contains(hierarchyName))
            throw new InvalidOperationException($"Hierarchy '{hierarchyName}' not found in table '{tableName}'");
        var hierarchy = table.Hierarchies[hierarchyName];

        if (parameters.Value.TryGetProperty("properties", out var props))
        {
            if (props.TryGetProperty("name", out var newNameElement) && !string.IsNullOrWhiteSpace(newNameElement.GetString()))
                hierarchy.Name = newNameElement.GetString()!;
            if (props.TryGetProperty("description", out var descriptionElement))
                hierarchy.Description = descriptionElement.GetString();
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, table = tableName, name = hierarchy.Name };
    }
}

public class ModelHierarchyDelete : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.hierarchyDelete";

    public ModelHierarchyDelete(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("table and name are required");
        var tableName = parameters.Value.GetProperty("table").GetString();
        var hierarchyName = parameters.Value.GetProperty("name").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(hierarchyName))
            throw new ArgumentException("table and name are required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (!table.Hierarchies.Contains(hierarchyName))
            throw new InvalidOperationException($"Hierarchy '{hierarchyName}' not found in table '{tableName}'");
        table.Hierarchies.Remove(hierarchyName);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, table = tableName, name = hierarchyName };
    }
}

public class ModelHierarchyAddLevel : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.hierarchyAddLevel";

    public ModelHierarchyAddLevel(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("table, hierarchy, name, column are required");
        var tableName = parameters.Value.GetProperty("table").GetString();
        var hierarchyName = parameters.Value.GetProperty("hierarchy").GetString();
        var levelName = parameters.Value.GetProperty("name").GetString();
        var columnName = parameters.Value.GetProperty("column").GetString();
        var ordinal = parameters.Value.TryGetProperty("ordinal", out var ordinalElement) && ordinalElement.ValueKind == JsonValueKind.Number
            ? ordinalElement.GetInt32()
            : int.MaxValue;

        if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(hierarchyName) || string.IsNullOrWhiteSpace(levelName) || string.IsNullOrWhiteSpace(columnName))
            throw new ArgumentException("table, hierarchy, name, column are required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (!table.Hierarchies.Contains(hierarchyName))
            throw new InvalidOperationException($"Hierarchy '{hierarchyName}' not found");
        if (!table.Columns.Contains(columnName))
            throw new InvalidOperationException($"Column '{columnName}' not found");

        var hierarchy = table.Hierarchies[hierarchyName];
        var nextOrdinal = ordinal == int.MaxValue ? hierarchy.Levels.Count : ordinal;
        hierarchy.Levels.Add(new Level
        {
            Name = levelName,
            Column = table.Columns[columnName],
            Ordinal = nextOrdinal
        });

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, table = tableName, hierarchy = hierarchyName, level = levelName };
    }
}

public class ModelHierarchyRemoveLevel : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.hierarchyRemoveLevel";

    public ModelHierarchyRemoveLevel(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("table, hierarchy, levelName are required");
        var tableName = parameters.Value.GetProperty("table").GetString();
        var hierarchyName = parameters.Value.GetProperty("hierarchy").GetString();
        var levelName = parameters.Value.GetProperty("levelName").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(hierarchyName) || string.IsNullOrWhiteSpace(levelName))
            throw new ArgumentException("table, hierarchy, levelName are required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (!table.Hierarchies.Contains(hierarchyName))
            throw new InvalidOperationException($"Hierarchy '{hierarchyName}' not found");
        var hierarchy = table.Hierarchies[hierarchyName];
        if (!hierarchy.Levels.Contains(levelName))
            throw new InvalidOperationException($"Level '{levelName}' not found");
        hierarchy.Levels.Remove(levelName);

        // Re-sequence the surviving levels' ordinals contiguously (0..n-1). Removing a level leaves a
        // gap in the ordinal sequence (e.g. removing the middle of 0,1,2 leaves 0,2), and the AS engine
        // rejects the save with "level '<X>' ... has an invalid index '<n>'" (observed live after a
        // hierarchy_reorder_levels + hierarchy_remove_level sequence; MCP_LIVE_MODEL_AUDIT.md,
        // 2026-07-06 smoke-test findings).
        var nextOrdinal = 0;
        foreach (var level in hierarchy.Levels.Cast<Microsoft.AnalysisServices.Tabular.Level>().OrderBy(l => l.Ordinal))
        {
            level.Ordinal = nextOrdinal++;
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, table = tableName, hierarchy = hierarchyName, levelName };
    }
}

public class ModelHierarchyReorderLevels : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.hierarchyReorderLevels";

    public ModelHierarchyReorderLevels(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("table, hierarchy, levelNames are required");
        var tableName = parameters.Value.GetProperty("table").GetString();
        var hierarchyName = parameters.Value.GetProperty("hierarchy").GetString();
        if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(hierarchyName))
            throw new ArgumentException("table and hierarchy are required");
        if (!parameters.Value.TryGetProperty("levelNames", out var levelNamesElement) || levelNamesElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("levelNames array is required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");
        var table = model.Tables[tableName];
        if (!table.Hierarchies.Contains(hierarchyName))
            throw new InvalidOperationException($"Hierarchy '{hierarchyName}' not found");
        var hierarchy = table.Hierarchies[hierarchyName];

        var ordinal = 0;
        foreach (var levelElement in levelNamesElement.EnumerateArray())
        {
            var levelName = levelElement.GetString();
            if (!string.IsNullOrWhiteSpace(levelName) && hierarchy.Levels.Contains(levelName))
            {
                hierarchy.Levels[levelName].Ordinal = ordinal;
                ordinal++;
            }
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, table = tableName, hierarchy = hierarchyName, reorderedLevels = ordinal };
    }
}
