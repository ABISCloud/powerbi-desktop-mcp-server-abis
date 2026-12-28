using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Relationship;

public class ModelRelationshipFind : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    public string Name => "model.relationshipFind";

    public ModelRelationshipFind(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("table", out var tableElement))
            throw new ArgumentException("table is required");

        var table = tableElement.GetString();
        if (string.IsNullOrWhiteSpace(table))
            throw new ArgumentException("table is required");

        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();

        var relationships = model.Relationships
            .Cast<SingleColumnRelationship>()
            .Where(r => string.Equals(r.FromTable?.Name, table, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.ToTable?.Name, table, StringComparison.OrdinalIgnoreCase))
            .Select(r => new
            {
                name = r.Name,
                fromTable = r.FromTable?.Name,
                fromColumn = r.FromColumn?.Name,
                toTable = r.ToTable?.Name,
                toColumn = r.ToColumn?.Name,
                isActive = r.IsActive,
                crossFilteringBehavior = r.CrossFilteringBehavior.ToString()
            })
            .ToList();

        object response = new
        {
            success = true,
            table,
            count = relationships.Count,
            relationships
        };
        return Task.FromResult<object?>(response);
    }
}

public class ModelRelationshipActivate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    public string Name => "model.relationshipActivate";

    public ModelRelationshipActivate(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        return await SetActiveStateAsync(parameters, true, cancellationToken);
    }

    private async Task<object?> SetActiveStateAsync(JsonElement? parameters, bool isActive, CancellationToken cancellationToken)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("name", out var nameElement))
            throw new ArgumentException("name is required");
        var name = nameElement.GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");

        _modelOperations.RefreshModel();
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var relationship = model.Relationships.Cast<SingleColumnRelationship>()
            .FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

        if (relationship == null)
            throw new InvalidOperationException($"Relationship '{name}' not found");

        relationship.IsActive = isActive;
        await _modelOperations.SaveChangesAsync(cancellationToken);
        _modelOperations.RefreshModel();

        if (_logger != null)
            await _logger.LogInfoAsync($"relationship_activate: '{name}' => {isActive}", cancellationToken);

        return new
        {
            success = true,
            name,
            isActive
        };
    }
}

public class ModelRelationshipDeactivate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    public string Name => "model.relationshipDeactivate";

    public ModelRelationshipDeactivate(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("name", out var nameElement))
            throw new ArgumentException("name is required");
        var name = nameElement.GetString();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");

        _modelOperations.RefreshModel();
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var relationship = model.Relationships.Cast<SingleColumnRelationship>()
            .FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

        if (relationship == null)
            throw new InvalidOperationException($"Relationship '{name}' not found");

        relationship.IsActive = false;
        await _modelOperations.SaveChangesAsync(cancellationToken);
        _modelOperations.RefreshModel();

        if (_logger != null)
            await _logger.LogInfoAsync($"relationship_deactivate: '{name}' => false", cancellationToken);

        return new
        {
            success = true,
            name,
            isActive = false
        };
    }
}
