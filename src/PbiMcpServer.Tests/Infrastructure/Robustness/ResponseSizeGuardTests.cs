using PbiMcpServer.Infrastructure.Robustness;
using Xunit;

namespace PbiMcpServer.Tests.Infrastructure.Robustness;

public class ResponseSizeGuardTests
{
    [Fact]
    public async Task GuardAsync_ReturnsInlineData_WhenPayloadIsSmall()
    {
        var payload = new { success = true, rows = new[] { new { id = 1 } } };

        var guarded = await ResponseSizeGuard.GuardAsync(
            payload,
            "run_dax",
            workspaceId: "ws-small",
            graphId: null,
            logger: null);

        Assert.False(guarded.SavedToFile);
        Assert.NotNull(guarded.Data);
        Assert.Contains("Response size", guarded.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GuardAsync_SavesMetafile_WhenPayloadExceedsLimit()
    {
        var workspaceId = $"ws-{Guid.NewGuid():N}";
        var payload = new
        {
            measures = Enumerable.Range(0, 12000)
                .Select(i => new { name = $"M{i}", expression = new string('X', 80) })
                .ToArray()
        };

        var guarded = await ResponseSizeGuard.GuardAsync(
            payload,
            "list_measures",
            workspaceId,
            graphId: null,
            logger: null);

        try
        {
            Assert.True(guarded.SavedToFile);
            Assert.NotNull(guarded.FilePath);
            Assert.True(File.Exists(guarded.FilePath));
            Assert.StartsWith(TestMetafilesFolder.Root, guarded.FilePath!, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(guarded.Summary);
            Assert.Contains("Response too large", guarded.Message, StringComparison.Ordinal);

            var fileContent = await File.ReadAllTextAsync(guarded.FilePath!);
            Assert.Contains("\"_summary\"", fileContent, StringComparison.Ordinal);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(guarded.FilePath))
            {
                var workspaceDir = Directory.GetParent(guarded.FilePath!)?.FullName;
                if (!string.IsNullOrWhiteSpace(workspaceDir) && Directory.Exists(workspaceDir))
                    Directory.Delete(workspaceDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task GuardAsync_Throws_WhenOversizeAndWorkspaceMissing()
    {
        var payload = new
        {
            rows = Enumerable.Range(0, 12000)
                .Select(i => new { id = i, value = new string('Y', 60) })
                .ToArray()
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ResponseSizeGuard.GuardAsync(
                payload,
                "run_dmv",
                workspaceId: null,
                graphId: null,
                logger: null));

        // Without ABIS the message has to say what happened, what to do, and where the limit goes away.
        Assert.StartsWith("The result of 'run_dmv' is too large to return in one answer", ex.Message, StringComparison.Ordinal);
        Assert.Contains("limit 300 KB", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Ask for less at a time", ex.Message, StringComparison.Ordinal);
        Assert.Contains("ABIS Desktop", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("workspaceId", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GuardAsync_BuildsSummaryAndPreview_ForGraphShapes()
    {
        var workspaceId = $"ws-{Guid.NewGuid():N}";
        var payload = new
        {
            nodes = Enumerable.Range(0, 6000).Select(i => new { id = i, type = "table" }).ToArray(),
            edges = Enumerable.Range(0, 6000).Select(i => new { from = i, to = i + 1, type = "lineage" }).ToArray()
        };

        var guarded = await ResponseSizeGuard.GuardAsync(
            payload,
            "graph_stats",
            workspaceId,
            graphId: null,
            logger: null);

        try
        {
            Assert.True(guarded.SavedToFile);
            Assert.NotNull(guarded.Summary);
            Assert.Equal(6000, Convert.ToInt32(guarded.Summary!["nodeCount"]));
            Assert.Equal(6000, Convert.ToInt32(guarded.Summary["edgeCount"]));
            Assert.NotNull(guarded.Preview);
            Assert.True(guarded.Preview!.ContainsKey("nodes"));
            Assert.True(guarded.Preview.ContainsKey("edges"));
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(guarded.FilePath))
            {
                var workspaceDir = Directory.GetParent(guarded.FilePath!)?.FullName;
                if (!string.IsNullOrWhiteSpace(workspaceDir) && Directory.Exists(workspaceDir))
                    Directory.Delete(workspaceDir, recursive: true);
            }
        }
    }
}
