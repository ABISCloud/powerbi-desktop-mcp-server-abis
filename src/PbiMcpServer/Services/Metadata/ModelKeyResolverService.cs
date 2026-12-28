using System.Security.Cryptography;
using System.Text;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Metadata;

/// <summary>
/// Service to resolve stable model keys for metadata registry
/// Alpha: Path hash only (no ABIS GUID logic)
/// </summary>
public class ModelKeyResolverService
{
    private readonly FileLogger? _logger;

    public ModelKeyResolverService(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Resolves model key from PBIX path hash (Alpha: path-hash only, no GUID)
    /// </summary>
    public virtual async Task<string> ResolveModelKeyAsync(Model? tomModel, string? pbixPath, CancellationToken cancellationToken = default)
    {
        // Priority 1: Use PBIX path hash (Alpha implementation)
        if (!string.IsNullOrEmpty(pbixPath))
        {
            var pathHash = GeneratePathHash(pbixPath);
            
            if (_logger != null)
                await _logger.LogInfoAsync($"Resolved model key from PBIX path hash: {pathHash}", cancellationToken);
            
            return pathHash;
        }
        
        // Fallback: Generate temporary key from database name (degraded mode)
        if (tomModel?.Database != null)
        {
            var fallbackKey = GeneratePathHash($"temp_{tomModel.Database.Name}");
            
            if (_logger != null)
                await _logger.LogWarningAsync($"No PBIX path provided, using fallback key: {fallbackKey} (degraded mode)", cancellationToken);
            
            return fallbackKey;
        }
        
        // Last resort: Generate from timestamp (should rarely happen)
        var lastResortKey = GeneratePathHash($"unknown_{DateTime.UtcNow:yyyyMMddHHmmss}");
        
        if (_logger != null)
            await _logger.LogWarningAsync($"No model or path available, using last resort key: {lastResortKey}", cancellationToken);
        
        return lastResortKey;
    }

    /// <summary>
    /// Generates SHA256 hash from PBIX file path (normalized, case-insensitive)
    /// </summary>
    public string GeneratePathHash(string path)
    {
        if (string.IsNullOrEmpty(path))
            throw new ArgumentException("Path cannot be null or empty", nameof(path));
        
        // Normalize path: full path, lowercase, consistent separators
        var normalizedPath = Path.GetFullPath(path).ToLowerInvariant();
        
        // Generate SHA256 hash
        using var sha256 = SHA256.Create();
        var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(normalizedPath));
        
        // Convert to hex string (lowercase)
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}

