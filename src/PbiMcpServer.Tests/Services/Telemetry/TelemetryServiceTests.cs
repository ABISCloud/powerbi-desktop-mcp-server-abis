using Xunit;
using PbiMcpServer.Services.Telemetry;

namespace PbiMcpServer.Tests.Services.Telemetry;

public class TelemetryServiceTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly TelemetryService _service;
    
    public TelemetryServiceTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"telemetry-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDirectory);
        _service = new TelemetryService(_testDirectory);
    }
    
    [Fact]
    public async Task LogEvent_WritesToFile()
    {
        // Arrange
        var evt = new GapAnalysisRequestedEvent
        {
            ModelSize = new ModelSizeInfo { Tables = 10, Columns = 50 }
        };
        
        // Act
        await _service.LogEventAsync(evt);
        
        // Assert
        var telemetryPath = Path.Combine(_testDirectory, "PbiMcpServer", "telemetry");
        var files = Directory.GetFiles(telemetryPath, "*.jsonl");
        Assert.Single(files);
        
        var content = await File.ReadAllTextAsync(files[0]);
        Assert.Contains("gap_analysis_requested", content);
    }
    
    [Fact]
    public async Task LogEvent_ThreadSafe_ConcurrentWrites()
    {
        // Arrange
        var tasks = new List<Task>();
        var eventCount = 100;
        
        // Act
        for (int i = 0; i < eventCount; i++)
        {
            var evt = new GapAnalysisRequestedEvent
            {
                ModelSize = new ModelSizeInfo { Tables = i }
            };
            tasks.Add(_service.LogEventAsync(evt));
        }
        
        await Task.WhenAll(tasks);
        
        // Assert
        var events = await _service.ReadEventsAsync(eventType: "gap_analysis_requested");
        Assert.Equal(eventCount, events.Count);
    }
    
    [Fact]
    public async Task ReadEvents_FiltersByEventType()
    {
        // Arrange
        await _service.LogEventAsync(new GapAnalysisRequestedEvent { ModelSize = new ModelSizeInfo() });
        await _service.LogEventAsync(new GapAnalysisCompletedEvent { Success = true, DurationMs = 50 });
        await _service.LogEventAsync(new GapAnalysisFailedEvent { ErrorMessage = "Test error" });
        
        // Act
        var completedEvents = await _service.ReadEventsAsync(eventType: "gap_analysis_completed");
        
        // Assert
        Assert.Single(completedEvents);
        Assert.IsType<GapAnalysisCompletedEvent>(completedEvents[0]);
    }
    
    [Fact]
    public async Task ReadEvents_FiltersByDateRange()
    {
        // Arrange
        await _service.LogEventAsync(new GapAnalysisRequestedEvent { ModelSize = new ModelSizeInfo() });
        
        // Act
        var futureEvents = await _service.ReadEventsAsync(from: DateTime.UtcNow.AddHours(1));
        var pastEvents = await _service.ReadEventsAsync(to: DateTime.UtcNow.AddHours(-1));
        var currentEvents = await _service.ReadEventsAsync(
            from: DateTime.UtcNow.AddMinutes(-1),
            to: DateTime.UtcNow.AddMinutes(1));
        
        // Assert
        Assert.Empty(futureEvents);
        Assert.Empty(pastEvents);
        Assert.Single(currentEvents);
    }
    
    public void Dispose()
    {
        _service.Dispose();
        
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

