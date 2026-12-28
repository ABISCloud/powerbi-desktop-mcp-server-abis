using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Hierarchy;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Write.Hierarchy;

/// <summary>
/// Regression test for MCP_LIVE_MODEL_AUDIT.md (2026-07-06 smoke-test findings):
/// removing a hierarchy level left the surviving levels' ordinals non-contiguous (e.g. 0,2 after
/// removing the middle of 0,1,2), which the AS engine rejects on save with
/// "level '&lt;X&gt;' ... has an invalid index '&lt;n&gt;'".
/// </summary>
public class ModelHierarchyRemoveLevelTests
{
    [Fact]
    public async Task RemoveLevel_ResequencesSurvivingOrdinalsContiguously()
    {
        var model = new Model();
        var table = new Table { Name = "Dim" };
        var colA = new DataColumn { Name = "A", DataType = DataType.Int64 };
        var colB = new DataColumn { Name = "B", DataType = DataType.Int64 };
        var colC = new DataColumn { Name = "C", DataType = DataType.Int64 };
        table.Columns.Add(colA);
        table.Columns.Add(colB);
        table.Columns.Add(colC);

        var hierarchy = new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "H" };
        hierarchy.Levels.Add(new Level { Name = "A", Column = colA, Ordinal = 0 });
        hierarchy.Levels.Add(new Level { Name = "B", Column = colB, Ordinal = 1 });
        hierarchy.Levels.Add(new Level { Name = "C", Column = colC, Ordinal = 2 });
        table.Hierarchies.Add(hierarchy);
        model.Tables.Add(table);

        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.GetModel()).Returns(model);
        modelOps.Setup(m => m.RefreshModel());
        modelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var capability = new ModelHierarchyRemoveLevel(modelOps.Object);
        var payload = JsonDocument.Parse("""{ "table": "Dim", "hierarchy": "H", "levelName": "B" }""").RootElement;

        var result = await capability.HandleAsync(payload);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());

        // The old code left ordinals {0, 2} here, which the engine rejects as an invalid index.
        var survivors = hierarchy.Levels.Cast<Level>().OrderBy(l => l.Ordinal).ToList();
        Assert.Equal(2, survivors.Count);
        Assert.Equal(0, survivors[0].Ordinal);
        Assert.Equal(1, survivors[1].Ordinal);
        Assert.Equal("A", survivors[0].Name);
        Assert.Equal("C", survivors[1].Name);
    }
}
