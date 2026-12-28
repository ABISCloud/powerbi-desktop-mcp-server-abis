using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Persists generated descriptions to a workspace-level JSON file.
/// This is decoupled from AnalysisContext to allow independent storage and retrieval.
/// File: AbisAutodoc_GeneratedDescriptions.json
/// Location: %APPDATA%\app_abis_desktop\metafiles\{workspaceId}\
/// Note: Files are saved at workspace level (overwrites existing).
/// </summary>
public class DescriptionsPersistence
{
    private readonly AutodocOutputDirectoryService _outputService;
    private const string DescriptionsFileName = "AbisAutodoc_GeneratedDescriptions.json";
    
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true
    };

    public DescriptionsPersistence(AutodocOutputDirectoryService outputService)
    {
        _outputService = outputService ?? throw new ArgumentNullException(nameof(outputService));
    }

    /// <summary>
    /// Saves generated descriptions to workspace-level JSON file (overwrites existing).
    /// </summary>
    public void Save(string workspaceId, DescriptionGenerationResult descriptions, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
            throw new ArgumentNullException(nameof(workspaceId));
        if (descriptions == null)
            throw new ArgumentNullException(nameof(descriptions));

        // Save at workspace level (not in graphId subfolder)
        var outputDir = _outputService.GetOrCreateWorkspaceDirectory(workspaceId);
        var filePath = Path.Combine(outputDir, DescriptionsFileName);

        // Create wrapper with metadata
        var persistedDescriptions = new PersistedDescriptions
        {
            WorkspaceId = workspaceId,
            SavedAt = DateTime.UtcNow,
            GeneratedDescriptions = descriptions
        };

        var json = JsonSerializer.Serialize(persistedDescriptions, _jsonOptions);
        File.WriteAllText(filePath, json);
    }

    /// <summary>
    /// Loads generated descriptions from the separate JSON file.
    /// Returns null if file doesn't exist or is invalid.
    /// </summary>
    public DescriptionGenerationResult? Load(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
            return null;

        try
        {
            // Try workspace level first (new location), then graph level (legacy)
            var workspaceDir = _outputService.GetWorkspaceDirectory(workspaceId);
            var filePath = Path.Combine(workspaceDir, DescriptionsFileName);
            
            if (!File.Exists(filePath) && !string.IsNullOrWhiteSpace(graphId))
            {
                // Fallback to graph-level for backward compatibility
                var graphDir = _outputService.GetOutputDirectory(workspaceId, graphId);
                filePath = Path.Combine(graphDir, DescriptionsFileName);
            }

            if (!File.Exists(filePath))
                return null;

            var json = File.ReadAllText(filePath);
            var persisted = JsonSerializer.Deserialize<PersistedDescriptions>(json, _jsonOptions);
            
            return persisted?.GeneratedDescriptions;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks if persisted descriptions exist for the given workspace.
    /// </summary>
    public bool Exists(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
            return false;

        try
        {
            // Check workspace level first (new location), then graph level (legacy)
            var workspaceDir = _outputService.GetWorkspaceDirectory(workspaceId);
            var filePath = Path.Combine(workspaceDir, DescriptionsFileName);
            
            if (File.Exists(filePath))
                return true;
                
            if (!string.IsNullOrWhiteSpace(graphId))
            {
                var graphDir = _outputService.GetOutputDirectory(workspaceId, graphId);
                filePath = Path.Combine(graphDir, DescriptionsFileName);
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
    /// Gets the path where descriptions would be persisted (workspace level).
    /// </summary>
    public string GetPath(string workspaceId, string? graphId = null)
    {
        var outputDir = _outputService.GetWorkspaceDirectory(workspaceId);
        return Path.Combine(outputDir, DescriptionsFileName);
    }

    /// <summary>
    /// Deletes the descriptions file if it exists (checks both locations).
    /// </summary>
    public void Delete(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
            return;

        try
        {
            // Delete from workspace level
            var workspaceDir = _outputService.GetWorkspaceDirectory(workspaceId);
            var workspaceFilePath = Path.Combine(workspaceDir, DescriptionsFileName);
            if (File.Exists(workspaceFilePath))
                File.Delete(workspaceFilePath);
                
            // Also delete from graph level (cleanup legacy files)
            if (!string.IsNullOrWhiteSpace(graphId))
            {
                var graphDir = _outputService.GetOutputDirectory(workspaceId, graphId);
                var graphFilePath = Path.Combine(graphDir, DescriptionsFileName);
                if (File.Exists(graphFilePath))
                    File.Delete(graphFilePath);
            }
        }
        catch
        {
            // Ignore deletion errors
        }
    }
}

/// <summary>
/// Serializable wrapper for descriptions persistence.
/// </summary>
internal class PersistedDescriptions
{
    public string? WorkspaceId { get; set; }
    public DateTime SavedAt { get; set; }
    public DescriptionGenerationResult? GeneratedDescriptions { get; set; }
}

