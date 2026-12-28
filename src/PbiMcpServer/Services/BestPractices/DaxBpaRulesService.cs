using System.Collections.ObjectModel;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.BestPractices;

namespace PbiMcpServer.Services.BestPractices;

public interface IDaxBpaRulesService
{
    Task<IReadOnlyList<DaxBpaRule>> GetRulesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Loads Microsoft BPA rules for DAX/model analysis from the embedded BPARules.json resource.
/// Source: https://github.com/microsoft/Analysis-Services/blob/master/BestPracticeRules/BPARules.json
/// </summary>
public class DaxBpaRulesService : IDaxBpaRulesService
{
    private const string ResourceName = "PbiMcpServer.Config.BPARules.json";
    private readonly ILogger<DaxBpaRulesService>? _logger;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private IReadOnlyList<DaxBpaRule>? _cachedRules;

    public DaxBpaRulesService(ILogger<DaxBpaRulesService>? logger = null)
    {
        _logger = logger;
    }

    public async Task<IReadOnlyList<DaxBpaRule>> GetRulesAsync(CancellationToken cancellationToken = default)
    {
        if (_cachedRules != null)
            return _cachedRules;

        await _loadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cachedRules != null)
                return _cachedRules;

            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' not found. Ensure BPARules.json is marked as EmbeddedResource in the csproj.");

            var rules = await JsonSerializer.DeserializeAsync<List<DaxBpaRule>>(
                stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true },
                cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("BPARules.json deserialized to null.");

            _cachedRules = new ReadOnlyCollection<DaxBpaRule>(rules);
            _logger?.LogInformation("Loaded {Count} Microsoft BPA rules from embedded resource.", _cachedRules.Count);
            return _cachedRules;
        }
        finally
        {
            _loadGate.Release();
        }
    }
}
