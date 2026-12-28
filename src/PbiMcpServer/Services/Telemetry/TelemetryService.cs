using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PbiMcpServer.Services.Telemetry;

/// <summary>
/// Thread-safe telemetry service with buffered writes and automatic rotation.
/// </summary>
public sealed class TelemetryService : IDisposable, IAsyncDisposable
{
    private readonly ConcurrentQueue<TelemetryEvent> _buffer = new();
    private readonly string _telemetryDirectory;
    private readonly string _sessionId;
    private readonly Timer _flushTimer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    
    private const int MaxBufferSize = 100;
    private const int FlushIntervalMs = 5000; // 5 seconds
    private const long MaxFileSizeBytes = 10 * 1024 * 1024; // 10 MB
    private const int RetentionDays = 90;
    
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };
    
    private bool _disposed;
    
    public TelemetryService(string? basePath = null)
    {
        _sessionId = Guid.NewGuid().ToString("N")[..8];
        
        var appData = basePath ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _telemetryDirectory = Path.Combine(appData, "PbiMcpServer", "telemetry");
        
        Directory.CreateDirectory(_telemetryDirectory);
        
        // Start flush timer
        _flushTimer = new Timer(
            async _ => await FlushAsync(),
            null,
            FlushIntervalMs,
            FlushIntervalMs);
        
        // Clean up old files on startup
        _ = Task.Run(() => CleanupOldFilesAsync(_cts.Token));
    }
    
    /// <summary>
    /// Log a telemetry event. Thread-safe and non-blocking.
    /// </summary>
    public void LogEvent(TelemetryEvent evt)
    {
        if (_disposed) return;
        
        // Enrich with session ID
        var enrichedEvent = evt with { SessionId = _sessionId };
        _buffer.Enqueue(enrichedEvent);
        
        // Trigger flush if buffer is full
        if (_buffer.Count >= MaxBufferSize)
        {
            _ = Task.Run(() => FlushAsync());
        }
    }
    
    /// <summary>
    /// Log a telemetry event asynchronously with guaranteed write.
    /// </summary>
    public async Task LogEventAsync(TelemetryEvent evt, CancellationToken ct = default)
    {
        LogEvent(evt);
        await FlushAsync(ct);
    }
    
    /// <summary>
    /// Flush buffered events to disk.
    /// </summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        if (_disposed || _buffer.IsEmpty) return;
        
        // Drain buffer
        var events = new List<TelemetryEvent>();
        while (_buffer.TryDequeue(out var evt))
        {
            events.Add(evt);
        }
        
        if (events.Count == 0) return;
        
        await _writeLock.WaitAsync(ct);
        try
        {
            await WriteEventsAsync(events, ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }
    
    private async Task WriteEventsAsync(List<TelemetryEvent> events, CancellationToken ct)
    {
        var targetFile = GetCurrentLogFile();
        var tempFile = targetFile + ".tmp";
        
        try
        {
            // Check if we need to rotate
            if (File.Exists(targetFile))
            {
                var fileInfo = new FileInfo(targetFile);
                if (fileInfo.Length >= MaxFileSizeBytes)
                {
                    targetFile = GetRotatedLogFile(targetFile);
                }
            }
            
            // Serialize events
            var lines = events.Select(e => JsonSerializer.Serialize(e, e.GetType(), JsonOptions));
            var content = string.Join(Environment.NewLine, lines) + Environment.NewLine;
            
            // Atomic write: write to temp, then append to target
            await File.WriteAllTextAsync(tempFile, content, ct);
            
            // Append to target file
            await using (var targetStream = new FileStream(
                targetFile, 
                FileMode.Append, 
                FileAccess.Write, 
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true))
            await using (var tempStream = File.OpenRead(tempFile))
            {
                await tempStream.CopyToAsync(targetStream, ct);
            }
            
            // Clean up temp file
            File.Delete(tempFile);
        }
        catch (Exception ex)
        {
            // Log to stderr but don't throw - telemetry should never break the app
            Console.Error.WriteLine($"[Telemetry] Write failed: {ex.Message}");
            
            // Try to clean up temp file
            try { if (File.Exists(tempFile)) File.Delete(tempFile); }
            catch { /* ignore */ }
        }
    }
    
    private string GetCurrentLogFile()
    {
        var date = DateTime.UtcNow.ToString("yyyy-MM-dd");
        return Path.Combine(_telemetryDirectory, $"telemetry-{date}.jsonl");
    }
    
    private string GetRotatedLogFile(string baseFile)
    {
        var baseName = Path.GetFileNameWithoutExtension(baseFile);
        var extension = Path.GetExtension(baseFile);
        var directory = Path.GetDirectoryName(baseFile)!;
        
        for (int i = 1; i < 1000; i++)
        {
            var rotatedName = $"{baseName}-{i:D3}{extension}";
            var rotatedPath = Path.Combine(directory, rotatedName);
            if (!File.Exists(rotatedPath))
            {
                return rotatedPath;
            }
        }
        
        // Fallback: use timestamp
        var timestamp = DateTime.UtcNow.ToString("HHmmss");
        return Path.Combine(directory, $"{baseName}-{timestamp}{extension}");
    }
    
    private Task CleanupOldFilesAsync(CancellationToken ct)
    {
        try
        {
            var cutoffDate = DateTime.UtcNow.AddDays(-RetentionDays);
            var files = Directory.GetFiles(_telemetryDirectory, "telemetry-*.jsonl");
            
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                
                var fileInfo = new FileInfo(file);
                if (fileInfo.LastWriteTimeUtc < cutoffDate)
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[Telemetry] Failed to delete old file {file}: {ex.Message}");
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Telemetry] Cleanup failed: {ex.Message}");
        }
        return Task.CompletedTask;
    }
    
    /// <summary>
    /// Read telemetry events for analysis (for testing/debugging)
    /// </summary>
    public async Task<List<TelemetryEvent>> ReadEventsAsync(
        DateTime? from = null,
        DateTime? to = null,
        string? eventType = null,
        CancellationToken ct = default)
    {
        var events = new List<TelemetryEvent>();
        var files = Directory.GetFiles(_telemetryDirectory, "telemetry-*.jsonl")
            .OrderBy(f => f)
            .ToList();
        
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            
            var lines = await File.ReadAllLinesAsync(file, ct);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                
                try
                {
                    // Parse as generic JSON first to get event type
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    
                    if (!root.TryGetProperty("eventType", out var eventTypeProp))
                        continue;
                    
                    var type = eventTypeProp.GetString();
                    if (eventType != null && type != eventType)
                        continue;
                    
                    if (root.TryGetProperty("timestamp", out var timestampProp))
                    {
                        var timestamp = timestampProp.GetDateTime();
                        if (from.HasValue && timestamp < from.Value) continue;
                        if (to.HasValue && timestamp > to.Value) continue;
                    }
                    
                    // Deserialize to specific type
                    TelemetryEvent? evt = type switch
                    {
                        "gap_analysis_requested" => JsonSerializer.Deserialize<GapAnalysisRequestedEvent>(line, JsonOptions),
                        "gap_analysis_completed" => JsonSerializer.Deserialize<GapAnalysisCompletedEvent>(line, JsonOptions),
                        "gap_analysis_failed" => JsonSerializer.Deserialize<GapAnalysisFailedEvent>(line, JsonOptions),
                        "user_feedback" => JsonSerializer.Deserialize<UserFeedbackEvent>(line, JsonOptions),
                        _ => null
                    };
                    
                    if (evt != null) events.Add(evt);
                }
                catch (JsonException)
                {
                    // Skip malformed lines
                }
            }
        }
        
        return events;
    }
    
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        
        _cts.Cancel();
        _flushTimer.Dispose();
        
        // Final flush (sync)
        FlushAsync().GetAwaiter().GetResult();
        
        _writeLock.Dispose();
        _cts.Dispose();
    }
    
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        
        _cts.Cancel();
        await _flushTimer.DisposeAsync();
        
        // Final flush
        await FlushAsync();
        
        _writeLock.Dispose();
        _cts.Dispose();
    }
}

