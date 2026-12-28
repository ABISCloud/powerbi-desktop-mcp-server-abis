using System;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Model Identity Tracking and Verification Service
/// Ensures operations target the correct Power BI model by tracking model identity
/// and verifying it before every operation.
/// </summary>
public class ModelIdentityService
{
    private readonly FileLogger? _logger;
    private ModelIdentity? _trackedIdentity;

    public ModelIdentityService(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Captures the current model identity for tracking
    /// </summary>
    public ModelIdentity CaptureModelIdentity(Model model, string? workspacePath = null, int? port = null)
    {
        if (model == null)
            throw new ArgumentNullException(nameof(model));
        
        // Handle case where Database might not be set (e.g., in tests)
        string modelId = "unknown";
        string modelName = "unknown";
        
        try
        {
            if (model.Database != null)
            {
                modelId = model.Database.ID ?? "unknown";
                modelName = model.Database.Name ?? "unknown";
            }
        }
        catch
        {
            // If Database property access throws, use defaults
        }
        
        var identity = new ModelIdentity
        {
            ModelId = modelId,
            ModelName = modelName,
            WorkspacePath = workspacePath,
            Port = port,
            LastModified = DateTime.UtcNow,
            SchemaHash = ComputeSchemaHash(model)
        };

        _trackedIdentity = identity;

        if (_logger != null)
            _ = _logger.LogInfoAsync($"ModelIdentityService: Captured model identity - Name: '{identity.ModelName}', ID: '{identity.ModelId}'");

        return identity;
    }

    /// <summary>
    /// Verifies that the current model matches the tracked identity
    /// </summary>
    /// <returns>True if model matches, false if mismatch detected</returns>
    public ModelVerificationResult VerifyModelIdentity(Model model, string? workspacePath = null, int? port = null)
    {
        if (_trackedIdentity == null)
        {
            // No tracked identity yet - capture current model
            CaptureModelIdentity(model, workspacePath, port);
            return new ModelVerificationResult
            {
                IsValid = true,
                IsFirstVerification = true
            };
        }

        // Handle case where Database might not be set (e.g., in tests)
        string currentModelId = model.Database?.ID ?? "unknown";
        string currentModelName = model.Database?.Name ?? "unknown";
        
        var currentIdentity = new ModelIdentity
        {
            ModelId = currentModelId,
            ModelName = currentModelName,
            WorkspacePath = workspacePath,
            Port = port,
            SchemaHash = ComputeSchemaHash(model)
        };

        // Verify model ID (most reliable)
        if (currentIdentity.ModelId != _trackedIdentity.ModelId)
        {
            var warning = $"Model ID mismatch! Expected '{_trackedIdentity.ModelId}' but found '{currentIdentity.ModelId}'. " +
                         $"Expected model: '{_trackedIdentity.ModelName}', Current model: '{currentIdentity.ModelName}'";

            if (_logger != null)
                _ = _logger.LogWarningAsync($"ModelIdentityService: {warning}");

            return new ModelVerificationResult
            {
                IsValid = false,
                MismatchReason = warning,
                ExpectedIdentity = _trackedIdentity,
                CurrentIdentity = currentIdentity
            };
        }

        // Verify model name (secondary check)
        if (currentIdentity.ModelName != _trackedIdentity.ModelName)
        {
            var warning = $"Model name mismatch! Expected '{_trackedIdentity.ModelName}' but found '{currentIdentity.ModelName}'. " +
                         $"Model ID matches, but name changed. This may indicate model rename.";

            if (_logger != null)
                _ = _logger.LogWarningAsync($"ModelIdentityService: {warning}");

            // Name mismatch is less critical - update tracked identity but warn
            _trackedIdentity.ModelName = currentIdentity.ModelName;
        }

        // Schema hash verification (optional - can detect structural changes)
        // Note: Schema changes are expected during write operations, so we don't fail on hash mismatch
        // This is more for detecting unexpected model switches

        return new ModelVerificationResult
        {
            IsValid = true,
            IsFirstVerification = false
        };
    }

    /// <summary>
    /// Computes a hash of the model schema for change detection
    /// </summary>
    private string ComputeSchemaHash(Model model)
    {
        var sb = new StringBuilder();
        
        // Include table names and column counts (lightweight hash)
        foreach (var table in model.Tables)
        {
            sb.Append($"{table.Name}:{table.Columns.Count}:{table.Measures.Count};");
        }

        var hashInput = sb.ToString();
        using (var sha256 = SHA256.Create())
        {
            var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(hashInput));
            return Convert.ToBase64String(hashBytes).Substring(0, 16); // First 16 chars for readability
        }
    }

    /// <summary>
    /// Clears the tracked identity (use when disconnecting or switching models)
    /// </summary>
    public void ClearTrackedIdentity()
    {
        _trackedIdentity = null;
        if (_logger != null)
            _ = _logger.LogInfoAsync("ModelIdentityService: Cleared tracked model identity");
    }

    /// <summary>
    /// Gets the currently tracked model identity
    /// </summary>
    public ModelIdentity? GetTrackedIdentity() => _trackedIdentity;
}

/// <summary>
/// Represents a model's identity for tracking and verification
/// </summary>
public class ModelIdentity
{
    public string ModelId { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string? WorkspacePath { get; set; }
    public int? Port { get; set; }
    public DateTime LastModified { get; set; }
    public string SchemaHash { get; set; } = string.Empty;
}

/// <summary>
/// Result of model identity verification
/// </summary>
public class ModelVerificationResult
{
    public bool IsValid { get; set; }
    public bool IsFirstVerification { get; set; }
    public string? MismatchReason { get; set; }
    public ModelIdentity? ExpectedIdentity { get; set; }
    public ModelIdentity? CurrentIdentity { get; set; }
}

