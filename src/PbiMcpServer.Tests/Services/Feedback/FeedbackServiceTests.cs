using Xunit;
using PbiMcpServer.Services.Feedback;
using PbiMcpServer.Services.Telemetry;

namespace PbiMcpServer.Tests.Services.Feedback;

public class FeedbackServiceTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly TelemetryService _telemetry;
    private readonly FeedbackService _service;
    
    public FeedbackServiceTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"feedback-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDirectory);
        _telemetry = new TelemetryService(_testDirectory);
        _service = new FeedbackService(_telemetry, _testDirectory);
    }
    
    [Fact]
    public void GenerateFeedbackId_ReturnsUniqueIds()
    {
        // Act
        var id1 = _service.GenerateFeedbackId();
        var id2 = _service.GenerateFeedbackId();
        
        // Assert
        Assert.NotEmpty(id1);
        Assert.NotEmpty(id2);
        Assert.NotEqual(id1, id2);
    }
    
    [Fact]
    public void GenerateFeedbackMarkdown_ContainsFeedbackLinks()
    {
        // Arrange
        var feedbackId = _service.GenerateFeedbackId();
        var context = new GapAnalysisContext
        {
            ModelName = "TestModel",
            TableCount = 10,
            ColumnCount = 50,
            TableCoveragePercent = 60.0,
            ColumnCoveragePercent = 45.0,
            RecommendationsCount = 5,
            GeneratedAt = DateTime.UtcNow
        };
        
        // Act
        var markdown = _service.GenerateFeedbackMarkdown(feedbackId, context);
        
        // Assert
        Assert.Contains(feedbackId, markdown);
        Assert.Contains("Gap-Analyse", markdown);
        Assert.Contains("feedback:", markdown);
    }
    
    [Fact]
    public async Task ProcessFeedback_ValidFormat_ReturnsSuccess()
    {
        // Arrange
        var feedbackId = _service.GenerateFeedbackId();
        var context = new GapAnalysisContext
        {
            ModelName = "TestModel",
            TableCount = 10
        };
        _service.GenerateFeedbackMarkdown(feedbackId, context); // Store context
        
        var input = $"feedback:{feedbackId}:helpful:yes";
        
        // Act
        var result = await _service.ProcessFeedbackAsync(input);
        
        // Assert
        Assert.True(result.IsSuccess);
        Assert.Contains("Danke", result.Message);
    }
    
    [Fact]
    public async Task ProcessFeedback_InvalidFormat_ReturnsFailure()
    {
        // Arrange
        var input = "invalid_format";
        
        // Act
        var result = await _service.ProcessFeedbackAsync(input);
        
        // Assert
        Assert.False(result.IsSuccess);
        Assert.Contains("Ungültig", result.Message);
    }
    
    [Fact]
    public async Task ProcessFeedback_ExpiredId_ReturnsFailure()
    {
        // Arrange
        var input = "feedback:expired_id:helpful:yes";
        
        // Act
        var result = await _service.ProcessFeedbackAsync(input);
        
        // Assert
        Assert.False(result.IsSuccess);
        Assert.Contains("nicht gefunden", result.Message);
    }
    
    [Fact]
    public async Task ProcessStructuredFeedback_Valid_ReturnsSuccess()
    {
        // Arrange
        var feedback = new StructuredFeedback
        {
            NpsScore = 8,
            AddedDescriptions = "yes",
            WouldUseAgain = true,
            Comment = "Very helpful!"
        };
        
        // Act
        var result = await _service.ProcessStructuredFeedbackAsync(feedback);
        
        // Assert
        Assert.True(result.IsSuccess);
        Assert.Contains("Danke", result.Message);
    }
    
    [Fact]
    public async Task ProcessStructuredFeedback_InvalidNps_ReturnsFailure()
    {
        // Arrange
        var feedback = new StructuredFeedback
        {
            NpsScore = 15 // Invalid: > 10
        };
        
        // Act
        var result = await _service.ProcessStructuredFeedbackAsync(feedback);
        
        // Assert
        Assert.False(result.IsSuccess);
        Assert.Contains("1 und 10", result.Message);
    }
    
    public void Dispose()
    {
        _telemetry.Dispose();
        
        try
        {
            if (Directory.Exists(_testDirectory))
            {
                Directory.Delete(_testDirectory, recursive: true);
            }
        }
        catch { /* ignore cleanup failures */ }
    }
}

