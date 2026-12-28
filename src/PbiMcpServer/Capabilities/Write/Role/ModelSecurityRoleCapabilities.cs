using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Role;

public class ModelSecurityRoleList : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.securityRoleList";

    public ModelSecurityRoleList(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var roles = model.Roles.Cast<ModelRole>().Select(r => new
        {
            name = r.Name,
            description = r.Description,
            modelPermission = r.ModelPermission.ToString(),
            tablePermissions = r.TablePermissions.Cast<TablePermission>().Select(tp => new
            {
                table = tp.Table?.Name,
                filterExpression = tp.FilterExpression
            }).ToList()
        }).ToList();

        return Task.FromResult<object?>(new { success = true, count = roles.Count, roles });
    }
}

public class ModelSecurityRoleCreate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.securityRoleCreate";

    public ModelSecurityRoleCreate(IModelOperations modelOperations, FileLogger? logger = null)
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
        if (model.Roles.Contains(name))
            throw new InvalidOperationException($"Role '{name}' already exists");

        var role = new ModelRole { Name = name };
        if (parameters.Value.TryGetProperty("description", out var descriptionElement))
            role.Description = descriptionElement.GetString();
        if (parameters.Value.TryGetProperty("modelPermission", out var permissionElement))
        {
            var permissionText = permissionElement.GetString();
            if (!string.IsNullOrWhiteSpace(permissionText) &&
                Enum.TryParse<ModelPermission>(permissionText, true, out var parsed))
            {
                role.ModelPermission = parsed;
            }
        }

        model.Roles.Add(role);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, name, message = $"Role '{name}' created" };
    }
}

public class ModelSecurityRoleUpdate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.securityRoleUpdate";

    public ModelSecurityRoleUpdate(IModelOperations modelOperations, FileLogger? logger = null)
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
        if (!model.Roles.Contains(name))
            throw new InvalidOperationException($"Role '{name}' not found");

        var role = model.Roles[name];
        if (parameters.Value.TryGetProperty("properties", out var props))
        {
            if (props.TryGetProperty("description", out var descriptionElement))
                role.Description = descriptionElement.GetString();
            if (props.TryGetProperty("modelPermission", out var permissionElement))
            {
                var permissionText = permissionElement.GetString();
                if (!string.IsNullOrWhiteSpace(permissionText) &&
                    Enum.TryParse<ModelPermission>(permissionText, true, out var parsed))
                {
                    role.ModelPermission = parsed;
                }
            }
        }

        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, name, message = $"Role '{name}' updated" };
    }
}

public class ModelSecurityRoleDelete : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.securityRoleDelete";

    public ModelSecurityRoleDelete(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("name and confirm are required");
        var name = parameters.Value.GetProperty("name").GetString();
        var confirm = parameters.Value.TryGetProperty("confirm", out var confirmElement) && confirmElement.ValueKind is JsonValueKind.True;
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("name is required");
        if (!confirm)
            throw new ArgumentException("confirm must be true");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Roles.Contains(name))
            throw new InvalidOperationException($"Role '{name}' not found");

        model.Roles.Remove(name);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, name, message = $"Role '{name}' deleted" };
    }
}

public class ModelSecurityRoleSetFilter : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.securityRoleSetFilter";

    public ModelSecurityRoleSetFilter(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("role, table, filterExpression are required");

        var roleName = parameters.Value.GetProperty("role").GetString();
        var tableName = parameters.Value.GetProperty("table").GetString();
        var filterExpression = parameters.Value.GetProperty("filterExpression").GetString();

        if (string.IsNullOrWhiteSpace(roleName) || string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(filterExpression))
            throw new ArgumentException("role, table, filterExpression are required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Roles.Contains(roleName))
            throw new InvalidOperationException($"Role '{roleName}' not found");
        if (!model.Tables.Contains(tableName))
            throw new InvalidOperationException($"Table '{tableName}' not found");

        var role = model.Roles[roleName];
        TablePermission? permission = role.TablePermissions.Cast<TablePermission>()
            .FirstOrDefault(tp => string.Equals(tp.Table?.Name, tableName, StringComparison.OrdinalIgnoreCase));
        if (permission == null)
        {
            permission = new TablePermission { Table = model.Tables[tableName] };
            role.TablePermissions.Add(permission);
        }

        permission.FilterExpression = filterExpression;
        await _modelOperations.SaveChangesAsync(cancellationToken);

        return new
        {
            success = true,
            role = roleName,
            table = tableName,
            filterExpression
        };
    }
}

public class ModelSecurityRoleRemoveFilter : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    public string Name => "model.securityRoleRemoveFilter";

    public ModelSecurityRoleRemoveFilter(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null)
            throw new ArgumentException("role and table are required");

        var roleName = parameters.Value.GetProperty("role").GetString();
        var tableName = parameters.Value.GetProperty("table").GetString();
        if (string.IsNullOrWhiteSpace(roleName) || string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("role and table are required");

        _modelOperations.RefreshModel();
        var model = _modelOperations.GetModel();
        if (!model.Roles.Contains(roleName))
            throw new InvalidOperationException($"Role '{roleName}' not found");

        var role = model.Roles[roleName];
        var permission = role.TablePermissions.Cast<TablePermission>()
            .FirstOrDefault(tp => string.Equals(tp.Table?.Name, tableName, StringComparison.OrdinalIgnoreCase));
        if (permission == null)
            throw new InvalidOperationException($"No RLS filter found for role '{roleName}' on table '{tableName}'");

        role.TablePermissions.Remove(permission);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        return new { success = true, role = roleName, table = tableName };
    }
}
