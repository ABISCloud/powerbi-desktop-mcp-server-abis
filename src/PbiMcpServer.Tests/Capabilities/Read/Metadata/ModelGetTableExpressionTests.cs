using System.Linq;
using System.Text.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Read.Metadata;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Read.Metadata;

public class ModelGetTableExpressionTests
{
    private readonly Mock<TomConnectionManager> _connectionManagerMock;
    private readonly ModelGetTableExpression _capability;

    public ModelGetTableExpressionTests()
    {
        _connectionManagerMock = new Mock<TomConnectionManager>(MockBehavior.Loose);
        _capability = new ModelGetTableExpression(_connectionManagerMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.getTableExpression", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldThrow_WhenTableMissing()
    {
        // Arrange
        using var doc = JsonDocument.Parse("{}");
        var parameters = doc.RootElement;

        // Act / Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _capability.HandleAsync(parameters));
    }

    // NOTE: Test for calculated table expression retrieval was removed because it requires
    // a real server connection (Server.Connected=true) which cannot be mocked in unit tests.
    // This capability should be tested via integration tests with a real Power BI model.
}



