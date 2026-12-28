using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Role;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;

namespace PbiMcpServer.Tests.Capabilities.Write.Role;

public class ModelSecurityRoleTests
{
    private readonly Mock<IModelOperations> _mockModelOps;
    private readonly Model _model;

    public ModelSecurityRoleTests()
    {
        _mockModelOps = new Mock<IModelOperations>();
        _model = new Model();
        _model.Tables.Add(new TabularTable { Name = "Sales" });

        _mockModelOps.Setup(m => m.GetModel()).Returns(_model);
        _mockModelOps.Setup(m => m.RefreshModel());
        _mockModelOps.Setup(m => m.EnsureConnected());
        _mockModelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static T DeserializeResult<T>(object? result)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        return System.Text.Json.JsonSerializer.Deserialize<T>(json)!;
    }

    // ─── Name properties ────────────────────────────────────────────────────

    [Fact] public void List_Name_IsCorrect() => Assert.Equal("model.securityRoleList", new ModelSecurityRoleList(_mockModelOps.Object).Name);
    [Fact] public void Create_Name_IsCorrect() => Assert.Equal("model.securityRoleCreate", new ModelSecurityRoleCreate(_mockModelOps.Object).Name);
    [Fact] public void Update_Name_IsCorrect() => Assert.Equal("model.securityRoleUpdate", new ModelSecurityRoleUpdate(_mockModelOps.Object).Name);
    [Fact] public void Delete_Name_IsCorrect() => Assert.Equal("model.securityRoleDelete", new ModelSecurityRoleDelete(_mockModelOps.Object).Name);
    [Fact] public void SetFilter_Name_IsCorrect() => Assert.Equal("model.securityRoleSetFilter", new ModelSecurityRoleSetFilter(_mockModelOps.Object).Name);
    [Fact] public void RemoveFilter_Name_IsCorrect() => Assert.Equal("model.securityRoleRemoveFilter", new ModelSecurityRoleRemoveFilter(_mockModelOps.Object).Name);

    // ─── List ────────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task List_EmptyModel_ReturnsEmptyList()
    {
        var result = await new ModelSecurityRoleList(_mockModelOps.Object).HandleAsync(null);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(0, json.GetProperty("count").GetInt32());
    }

    [Fact(Timeout = 5000)]
    public async Task List_WithExistingRoles_ReturnsCount()
    {
        _model.Roles.Add(new ModelRole { Name = "Analyst" });
        _model.Roles.Add(new ModelRole { Name = "Manager" });

        var result = await new ModelSecurityRoleList(_mockModelOps.Object).HandleAsync(null);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.Equal(2, json.GetProperty("count").GetInt32());
    }

    // ─── Create ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Create_AddsRoleToModel()
    {
        var result = await new ModelSecurityRoleCreate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "RegionFilter" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(_model.Roles.Contains("RegionFilter"));
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task Create_WithDescription_SetsDescription()
    {
        await new ModelSecurityRoleCreate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "RoleA", "description": "Read-only access" }"""));

        Assert.Equal("Read-only access", _model.Roles["RoleA"].Description);
    }

    [Fact(Timeout = 5000)]
    public async Task Create_DuplicateName_ThrowsInvalidOperationException()
    {
        _model.Roles.Add(new ModelRole { Name = "Existing" });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelSecurityRoleCreate(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "Existing" }""")));
    }

    [Fact(Timeout = 5000)]
    public async Task Create_MissingName_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => new ModelSecurityRoleCreate(_mockModelOps.Object)
                .HandleAsync(Parse("""{}""")));
    }

    // ─── Update ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Update_ChangesDescription()
    {
        _model.Roles.Add(new ModelRole { Name = "Analyst", Description = "Old" });

        await new ModelSecurityRoleUpdate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "Analyst", "properties": { "description": "Updated description" } }"""));

        Assert.Equal("Updated description", _model.Roles["Analyst"].Description);
    }

    [Fact(Timeout = 5000)]
    public async Task Update_RoleNotFound_ThrowsInvalidOperationException()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelSecurityRoleUpdate(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "Ghost", "properties": {} }""")));

        Assert.Contains("Ghost", ex.Message);
    }

    // ─── Delete ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Delete_RemovesRoleFromModel()
    {
        _model.Roles.Add(new ModelRole { Name = "ToDelete" });

        var result = await new ModelSecurityRoleDelete(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "ToDelete", "confirm": true }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.False(_model.Roles.Contains("ToDelete"));
    }

    [Fact(Timeout = 5000)]
    public async Task Delete_WithoutConfirm_ThrowsArgumentException()
    {
        _model.Roles.Add(new ModelRole { Name = "Protected" });

        await Assert.ThrowsAsync<ArgumentException>(
            () => new ModelSecurityRoleDelete(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "Protected", "confirm": false }""")));
    }

    [Fact(Timeout = 5000)]
    public async Task Delete_NotFound_ThrowsInvalidOperationException()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelSecurityRoleDelete(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "Ghost", "confirm": true }""")));
    }

    // ─── SetFilter ───────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task SetFilter_AddsTablePermission()
    {
        _model.Roles.Add(new ModelRole { Name = "RegionAnalyst" });

        var result = await new ModelSecurityRoleSetFilter(_mockModelOps.Object)
            .HandleAsync(Parse("""
            {
              "role": "RegionAnalyst",
              "table": "Sales",
              "filterExpression": "[Region] = \"North\""
            }
            """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        var permissions = _model.Roles["RegionAnalyst"].TablePermissions.Cast<TablePermission>().ToList();
        Assert.Single(permissions);
        Assert.Equal("[Region] = \"North\"", permissions[0].FilterExpression);
    }

    [Fact(Timeout = 5000)]
    public async Task SetFilter_RoleNotFound_ThrowsInvalidOperationException()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelSecurityRoleSetFilter(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "role": "Ghost", "table": "Sales", "filterExpression": "1=1" }""")));
    }

    [Fact(Timeout = 5000)]
    public async Task SetFilter_TableNotFound_ThrowsInvalidOperationException()
    {
        _model.Roles.Add(new ModelRole { Name = "RoleA" });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelSecurityRoleSetFilter(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "role": "RoleA", "table": "GhostTable", "filterExpression": "1=1" }""")));
    }

    // ─── RemoveFilter ────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task RemoveFilter_RemovesTablePermission()
    {
        var role = new ModelRole { Name = "RoleWithFilter" };
        var permission = new TablePermission
        {
            Table = _model.Tables["Sales"],
            FilterExpression = "[Region] = \"East\""
        };
        role.TablePermissions.Add(permission);
        _model.Roles.Add(role);

        var result = await new ModelSecurityRoleRemoveFilter(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "role": "RoleWithFilter", "table": "Sales" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Empty(_model.Roles["RoleWithFilter"].TablePermissions.Cast<TablePermission>());
    }

    [Fact(Timeout = 5000)]
    public async Task RemoveFilter_NoPermissionExists_ThrowsInvalidOperationException()
    {
        _model.Roles.Add(new ModelRole { Name = "EmptyRole" });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelSecurityRoleRemoveFilter(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "role": "EmptyRole", "table": "Sales" }""")));
    }
}
