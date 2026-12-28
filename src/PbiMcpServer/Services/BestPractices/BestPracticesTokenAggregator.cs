using System.Text.Json;
using PbiMcpServer.Models.BestPractices;

namespace PbiMcpServer.Services.BestPractices;

public interface IBestPracticesTokenAggregator
{
    Task RecordAsync(BestPracticesTokenUsage usage, CancellationToken cancellationToken = default);
}

/// <summary>
/// Persists token usage for AI-based best practices analysis to a local JSONL log for billing aggregation.
/// </summary>
public class BestPracticesTokenAggregator : IBestPracticesTokenAggregator
{
    private readonly string _logDirectory;
    private readonly string _logFilePath;

    public BestPracticesTokenAggregator()
    {
        _logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiMcpServer", "TokenUsage");
        _logFilePath = Path.Combine(_logDirectory, "token-usage.log");
    }

    public async Task RecordAsync(BestPracticesTokenUsage usage, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(usage);

        Directory.CreateDirectory(_logDirectory);

        var json = JsonSerializer.Serialize(usage, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        });

        await using var stream = new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 4096, useAsync: true);
        await using var writer = new StreamWriter(stream);
        await writer.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
    }
}
