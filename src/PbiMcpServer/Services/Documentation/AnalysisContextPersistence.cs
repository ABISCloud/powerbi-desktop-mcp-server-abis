using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using PbiMcpServer.Models.Documentation;
using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Persists and loads AnalysisContext to/from JSON files on disk.
/// This is the single source of truth for analysis data - no in-memory cache.
/// The Model reference is NOT persisted (reattach from live connection when needed).
/// </summary>
public class AnalysisContextPersistence
{
    private readonly AutodocOutputDirectoryService _outputService;
    private const string ContextFileName = "AbisAutodoc_AnalysisContext.json";
    
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true  // Handle both PascalCase and camelCase during deserialization
    };

    public AnalysisContextPersistence(AutodocOutputDirectoryService outputService)
    {
        _outputService = outputService ?? throw new ArgumentNullException(nameof(outputService));
    }

    /// <summary>
    /// Namespaces that contain non-serializable TOM/AS objects.
    /// These objects have deep graphs with Encoding and other non-serializable types.
    /// </summary>
    private static readonly string[] NonSerializableNamespaces = new[]
    {
        "Microsoft.AnalysisServices",
        "System.Text.Encoding",
        "System.IO"
    };

    /// <summary>
    /// Keys that should be excluded from AnalysisContext persistence.
    /// These are persisted separately via dedicated files in the ABIS workspace.
    /// </summary>
    private static readonly HashSet<string> ExcludedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        // Persisted separately in dedicated files
        "generatedDescriptions",  // Persisted via DescriptionsPersistence
        "dbml",                   // Persisted in DBML files
        "tables",                 // Table/column descriptions in separate files
        "measures",               // Measure descriptions in separate files
        
        // ABIS workspace slices - already available in ABIS Desktop, no need to duplicate
        "abisHealth",             // ABIS health status from workspace
        "abisSlices",             // All ABIS slices from workspace
        "abisComplianceResult",   // ABIS compliance results from workspace
        "applicationContextSlice",// Application context from workspace
        "workspaceSlice",         // Workspace data from workspace
        "sliceIndexSlice",        // Slice index from workspace
        "nodeEdgeRulesSlice",     // Node/edge rules from workspace
        "toonReportContent"       // Toon report content from workspace
    };

    /// <summary>
    /// Checks if a type belongs to a non-serializable namespace.
    /// </summary>
    private static bool IsNonSerializableType(Type? type)
    {
        if (type == null) return false;
        var ns = type.Namespace;
        if (string.IsNullOrEmpty(ns)) return false;
        return NonSerializableNamespaces.Any(blocked => ns.StartsWith(blocked, StringComparison.Ordinal));
    }

    /// <summary>
    /// Checks if a value contains non-serializable types (including in collections).
    /// </summary>
    private static bool ContainsNonSerializableType(object? value)
    {
        if (value == null) return false;
        
        var type = value.GetType();
        
        // Direct type check
        if (IsNonSerializableType(type)) return true;
        
        // Check generic type arguments
        if (type.IsGenericType)
        {
            foreach (var arg in type.GetGenericArguments())
            {
                if (IsNonSerializableType(arg)) return true;
            }
        }
        
        // Check collection element types
        if (value is System.Collections.IEnumerable enumerable && value is not string)
        {
            foreach (var item in enumerable)
            {
                if (item != null && IsNonSerializableType(item.GetType()))
                    return true;
                // Only check first few items to avoid performance issues
                break;
            }
        }
        
        return false;
    }

    /// <summary>
    /// Saves the analysis context to disk. Only SharedState is persisted.
    /// Non-serializable objects (TOM objects, Encoding, etc.) are filtered out.
    /// </summary>
    public void Save(string workspaceId, string graphId, AnalysisContext context)
    {
        var persistedContext = BuildPersistedContext(workspaceId, graphId, context);

        // Save at workspace level (primary location - not in graphId subfolder)
        var outputDir = _outputService.GetOrCreateWorkspaceDirectory(workspaceId);
        var filePath = Path.Combine(outputDir, ContextFileName);

        var json = JsonSerializer.Serialize(persistedContext, _jsonOptions);
        File.WriteAllText(filePath, json);
    }

    /// <summary>
    /// Loads the analysis context from disk.
    /// Returns null if the file doesn't exist or is invalid.
    /// The Model reference will be null - caller must reattach if needed.
    /// </summary>
    public AnalysisContext? Load(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
            return null;

        try
        {
            // Try workspace level first (new location), then graph level (legacy)
            var workspaceDir = _outputService.GetWorkspaceDirectory(workspaceId);
            var filePath = Path.Combine(workspaceDir, ContextFileName);
            
            if (!File.Exists(filePath) && !string.IsNullOrWhiteSpace(graphId))
            {
                // Fallback to graph-level for backward compatibility
                var graphDir = _outputService.GetOutputDirectory(workspaceId, graphId);
                filePath = Path.Combine(graphDir, ContextFileName);
            }

            if (!File.Exists(filePath))
                return null;

            var json = File.ReadAllText(filePath);
            var persisted = JsonSerializer.Deserialize<PersistedAnalysisContext>(json, _jsonOptions);
            
            if (persisted?.SharedState == null)
                return null;

            // Reconstruct AnalysisContext from persisted data
            var context = new AnalysisContext();
            foreach (var kvp in persisted.SharedState)
            {
                context.SharedState[kvp.Key] = kvp.Value;
            }

            return context;
        }
        catch (Exception)
        {
            // If loading fails for any reason, return null
            return null;
        }
    }

    /// <summary>
    /// Checks if persisted context exists for the given workspace.
    /// </summary>
    public bool Exists(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
            return false;

        try
        {
            // Check workspace level first (new location), then graph level (legacy)
            var workspaceDir = _outputService.GetWorkspaceDirectory(workspaceId);
            var filePath = Path.Combine(workspaceDir, ContextFileName);
            
            if (File.Exists(filePath))
                return true;
                
            if (!string.IsNullOrWhiteSpace(graphId))
            {
                var graphDir = _outputService.GetOutputDirectory(workspaceId, graphId);
                filePath = Path.Combine(graphDir, ContextFileName);
                return File.Exists(filePath);
            }
            
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Gets the path where the context would be persisted (workspace level).
    /// </summary>
    public string GetPath(string workspaceId, string? graphId = null)
    {
        var outputDir = _outputService.GetWorkspaceDirectory(workspaceId);
        return Path.Combine(outputDir, ContextFileName);
    }

    /// <summary>
    /// Validates that the persisted context is still fresh by comparing modelPath.
    /// Returns a validation result indicating whether the context is valid for use.
    /// </summary>
    /// <param name="workspaceId">The workspace ID to check.</param>
    /// <param name="graphId">Optional graph ID for scoped context.</param>
    /// <param name="currentModelPath">The current modelPath from ABIS workspace slice.</param>
    /// <returns>Validation result with details about staleness.</returns>
    public ContextValidationResult ValidateContextFreshness(
        string workspaceId, 
        string? graphId, 
        string currentModelPath)
    {
        if (string.IsNullOrEmpty(workspaceId))
        {
            return ContextValidationResult.Invalid(
                "workspaceId is required for context validation.");
        }

        if (string.IsNullOrWhiteSpace(currentModelPath))
        {
            return ContextValidationResult.Invalid(
                "currentModelPath is required for context validation.");
        }

        var filePath = GetPath(workspaceId, graphId);
        if (!File.Exists(filePath))
        {
            return ContextValidationResult.NotFound(
                $"No persisted context found at: {filePath}");
        }

        try
        {
            var json = File.ReadAllText(filePath);
            var persisted = JsonSerializer.Deserialize<PersistedAnalysisContext>(json, _jsonOptions);
            
            if (persisted?.SharedState == null)
            {
                return ContextValidationResult.Invalid(
                    "Persisted context is corrupted or empty.");
            }

            // Extract modelPath from persisted SharedState
            string? persistedModelPath = null;
            if (persisted.SharedState.TryGetValue("modelPath", out var modelPathObj))
            {
                persistedModelPath = modelPathObj switch
                {
                    string s => s,
                    JsonElement je when je.ValueKind == JsonValueKind.String => je.GetString(),
                    _ => null
                };
            }

            if (string.IsNullOrWhiteSpace(persistedModelPath))
            {
                return ContextValidationResult.Invalid(
                    "Persisted context does not contain modelPath. Context may be corrupted or from an older version.");
            }

            // Normalize paths for comparison (case-insensitive on Windows)
            var normalizedCurrent = Path.GetFullPath(currentModelPath).TrimEnd(Path.DirectorySeparatorChar);
            var normalizedPersisted = Path.GetFullPath(persistedModelPath).TrimEnd(Path.DirectorySeparatorChar);

            if (!normalizedCurrent.Equals(normalizedPersisted, StringComparison.OrdinalIgnoreCase))
            {
                return ContextValidationResult.Stale(
                    persistedModelPath,
                    currentModelPath,
                    persisted.SavedAt,
                    $"Model path mismatch. Persisted context was created for model '{persistedModelPath}' " +
                    $"but current ABIS workspace points to '{currentModelPath}'. " +
                    "Run 'auto_document_project' to refresh the analysis context for the current model.");
            }

            // Context is fresh
            return ContextValidationResult.Valid(
                persistedModelPath,
                persisted.SavedAt);
        }
        catch (Exception ex)
        {
            return ContextValidationResult.Invalid(
                $"Failed to validate persisted context: {ex.Message}");
        }
    }

    /// <summary>
    /// Loads the analysis context from disk with optional freshness validation.
    /// If currentModelPath is provided and doesn't match, throws an exception.
    /// </summary>
    /// <param name="workspaceId">Workspace ID.</param>
    /// <param name="graphId">Optional graph ID.</param>
    /// <param name="currentModelPath">Optional current model path for freshness validation.</param>
    /// <returns>Loaded context or null.</returns>
    /// <exception cref="StaleContextException">Thrown if context is stale and currentModelPath was provided.</exception>
    public AnalysisContext? LoadWithValidation(
        string workspaceId, 
        string? graphId = null, 
        string? currentModelPath = null)
    {
        // If no model path provided, skip validation (backward compatibility)
        if (string.IsNullOrWhiteSpace(currentModelPath))
        {
            return Load(workspaceId, graphId);
        }

        // Validate freshness
        var validation = ValidateContextFreshness(workspaceId, graphId, currentModelPath);
        
        if (validation.Status == ContextValidationStatus.Stale)
        {
            throw new StaleContextException(
                validation.Message,
                validation.PersistedModelPath,
                validation.CurrentModelPath,
                validation.PersistedAt);
        }

        if (validation.Status == ContextValidationStatus.NotFound)
        {
            return null;
        }

        if (validation.Status == ContextValidationStatus.Invalid)
        {
            throw new InvalidOperationException(validation.Message);
        }

        // Context is valid, load it
        return Load(workspaceId, graphId);
    }

    private PersistedAnalysisContext BuildPersistedContext(string workspaceId, string graphId, AnalysisContext context)
    {
        if (string.IsNullOrEmpty(workspaceId))
            throw new ArgumentNullException(nameof(workspaceId));
        if (string.IsNullOrWhiteSpace(graphId))
            throw new ArgumentNullException(nameof(graphId));
        if (context == null)
            throw new ArgumentNullException(nameof(context));

        // Filter SharedState to only include serializable values
        var serializableState = new Dictionary<string, object>();
        var skippedKeys = new List<string>();
        
        foreach (var kvp in context.SharedState)
        {
            // Skip keys that are persisted separately (e.g., generatedDescriptions)
            if (ExcludedKeys.Contains(kvp.Key))
            {
                skippedKeys.Add(kvp.Key);
                continue;
            }

            // First, check if the type is known non-serializable (fast path)
            if (ContainsNonSerializableType(kvp.Value))
            {
                skippedKeys.Add(kvp.Key);
                continue;
            }
            
            try
            {
                // Test serialization by wrapping in a dictionary (matches final serialization behavior)
                var testDict = new Dictionary<string, object> { [kvp.Key] = kvp.Value };
                _ = JsonSerializer.Serialize(testDict, _jsonOptions);
                serializableState[kvp.Key] = kvp.Value;
            }
            catch
            {
                // Skip non-serializable values
                skippedKeys.Add(kvp.Key);
            }
        }

        return new PersistedAnalysisContext
        {
            WorkspaceId = workspaceId,
            GraphId = graphId,
            SavedAt = DateTime.UtcNow,
            SharedState = serializableState,
            SkippedKeys = skippedKeys.Count > 0 ? skippedKeys : null
        };
    }
}

/// <summary>
/// Serializable wrapper for AnalysisContext persistence.
/// </summary>
internal class PersistedAnalysisContext
{
    public string? WorkspaceId { get; set; }
    public string? GraphId { get; set; }
    public DateTime SavedAt { get; set; }
    public Dictionary<string, object> SharedState { get; set; } = new();
    public List<string>? SkippedKeys { get; set; }
}

/// <summary>
/// Status of context validation.
/// </summary>
public enum ContextValidationStatus
{
    /// <summary>Context is valid and matches current model.</summary>
    Valid,
    /// <summary>Context exists but is stale (model path changed).</summary>
    Stale,
    /// <summary>No persisted context found.</summary>
    NotFound,
    /// <summary>Context is invalid or corrupted.</summary>
    Invalid
}

/// <summary>
/// Result of context freshness validation.
/// </summary>
public class ContextValidationResult
{
    public ContextValidationStatus Status { get; private set; }
    public string Message { get; private set; } = string.Empty;
    public string? PersistedModelPath { get; private set; }
    public string? CurrentModelPath { get; private set; }
    public DateTime? PersistedAt { get; private set; }

    private ContextValidationResult() { }

    public static ContextValidationResult Valid(string persistedModelPath, DateTime persistedAt)
    {
        return new ContextValidationResult
        {
            Status = ContextValidationStatus.Valid,
            Message = "Context is valid and up-to-date.",
            PersistedModelPath = persistedModelPath,
            PersistedAt = persistedAt
        };
    }

    public static ContextValidationResult Stale(
        string persistedModelPath, 
        string currentModelPath, 
        DateTime persistedAt,
        string message)
    {
        return new ContextValidationResult
        {
            Status = ContextValidationStatus.Stale,
            Message = message,
            PersistedModelPath = persistedModelPath,
            CurrentModelPath = currentModelPath,
            PersistedAt = persistedAt
        };
    }

    public static ContextValidationResult NotFound(string message)
    {
        return new ContextValidationResult
        {
            Status = ContextValidationStatus.NotFound,
            Message = message
        };
    }

    public static ContextValidationResult Invalid(string message)
    {
        return new ContextValidationResult
        {
            Status = ContextValidationStatus.Invalid,
            Message = message
        };
    }
}

/// <summary>
/// Exception thrown when attempting to load a stale analysis context.
/// The persisted context's modelPath does not match the current ABIS workspace's modelPath.
/// </summary>
public class StaleContextException : InvalidOperationException
{
    public string? PersistedModelPath { get; }
    public string? CurrentModelPath { get; }
    public DateTime? PersistedAt { get; }

    public StaleContextException(
        string message,
        string? persistedModelPath,
        string? currentModelPath,
        DateTime? persistedAt)
        : base(message)
    {
        PersistedModelPath = persistedModelPath;
        CurrentModelPath = currentModelPath;
        PersistedAt = persistedAt;
    }
}

