using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PbiMcpServer.Models.Documentation.Faq;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Persists and loads pre-computed AutodocFaq to/from JSON files.
/// Enables FAQ formatting even after server restarts without re-running analysis.
/// </summary>
public class AutodocFaqPersistence
{
    private readonly AutodocOutputDirectoryService _outputService;
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public AutodocFaqPersistence(AutodocOutputDirectoryService outputService)
    {
        _outputService = outputService ?? throw new ArgumentNullException(nameof(outputService));
    }

    /// <summary>
    /// Saves the computed FAQ to workspace-level JSON file (overwrites existing).
    /// </summary>
    public void Save(string workspaceId, AutodocFaq faq, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
            throw new ArgumentNullException(nameof(workspaceId));
        if (faq == null)
            throw new ArgumentNullException(nameof(faq));

        // Save at workspace level (primary location - not in graphId subfolder)
        var outputDir = _outputService.GetOrCreateWorkspaceDirectory(workspaceId);
        var filePath = Path.Combine(outputDir, AutodocOutputDirectoryService.FileNames.ContextJson);

        var json = JsonSerializer.Serialize(faq, _jsonOptions);
        File.WriteAllText(filePath, json);
    }

    /// <summary>
    /// Loads the pre-computed FAQ from a JSON file.
    /// Returns null if the file doesn't exist or is invalid.
    /// </summary>
    public AutodocFaq? Load(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
        {
            return null;
        }

        try
        {
            // Try workspace level first (new location), then graph level (legacy)
            var workspaceDir = _outputService.GetWorkspaceDirectory(workspaceId);
            var filePath = Path.Combine(workspaceDir, AutodocOutputDirectoryService.FileNames.ContextJson);
            
            if (!File.Exists(filePath) && !string.IsNullOrWhiteSpace(graphId))
            {
                // Fallback to graph-level for backward compatibility
                var graphDir = _outputService.GetOutputDirectory(workspaceId, graphId);
                filePath = Path.Combine(graphDir, AutodocOutputDirectoryService.FileNames.ContextJson);
            }

            if (!File.Exists(filePath))
            {
                return null;
            }

            var json = File.ReadAllText(filePath);
            var result = JsonSerializer.Deserialize<AutodocFaq>(json, _jsonOptions);
            
            return result;
        }
        catch (Exception ex)
        {
            // If loading fails for any reason, return null
            return null;
        }
    }

    /// <summary>
    /// Checks if persisted FAQ exists for the given workspace.
    /// </summary>
    public bool Exists(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrEmpty(workspaceId))
            return false;

        try
        {
            // Check workspace level first (new location), then graph level (legacy)
            var workspaceDir = _outputService.GetWorkspaceDirectory(workspaceId);
            var filePath = Path.Combine(workspaceDir, AutodocOutputDirectoryService.FileNames.ContextJson);
            
            if (File.Exists(filePath))
                return true;
                
            if (!string.IsNullOrWhiteSpace(graphId))
            {
                var graphDir = _outputService.GetOutputDirectory(workspaceId, graphId);
                filePath = Path.Combine(graphDir, AutodocOutputDirectoryService.FileNames.ContextJson);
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
    /// Gets the path where the FAQ would be persisted (workspace level).
    /// </summary>
    public string GetPath(string workspaceId, string? graphId = null)
    {
        var outputDir = _outputService.GetWorkspaceDirectory(workspaceId);
        return Path.Combine(outputDir, AutodocOutputDirectoryService.FileNames.ContextJson);
    }
}

