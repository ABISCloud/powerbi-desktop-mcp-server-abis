using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PbiMcpServer.Models.Analysis;
using PbiMcpServer.Services.Documentation;

namespace PbiMcpServer.Services.Analysis;

/// <summary>
/// Persists measure dependency graph results to a workspace-level JSON file.
/// File name: AbisAutodoc_MeasureDependencies.json
/// Location: %APPDATA%\app_abis_desktop\metafiles\{workspaceId}\
/// Note: Files are saved at workspace level (overwrites existing).
/// </summary>
public sealed class MeasureDependenciesPersistence
{
    private const string FileName = "AbisAutodoc_MeasureDependencies.json";
    private readonly AutodocOutputDirectoryService _outputDirectoryService;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public MeasureDependenciesPersistence(AutodocOutputDirectoryService outputDirectoryService)
    {
        _outputDirectoryService = outputDirectoryService ?? throw new ArgumentNullException(nameof(outputDirectoryService));
    }

    public string Save(string workspaceId, MeasureDependencyResult analysis, string? graphId = null)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
            throw new ArgumentNullException(nameof(workspaceId));
        ArgumentNullException.ThrowIfNull(analysis);

        // Save at workspace level (not in graphId subfolder)
        var outputDir = _outputDirectoryService.GetOrCreateWorkspaceDirectory(workspaceId);
        var filePath = Path.Combine(outputDir, FileName);

        var wrapper = new PersistedMeasureDependencies
        {
            WorkspaceId = workspaceId,
            GraphId = graphId,
            Analysis = analysis,
            SavedAt = DateTime.UtcNow
        };

        var json = JsonSerializer.Serialize(wrapper, SerializerOptions);
        File.WriteAllText(filePath, json);
        return filePath;
    }

    public PersistedMeasureDependencies? Load(string workspaceId, string? graphId = null)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
            return null;

        // Try workspace level first (new location), then graph level (legacy)
        var workspaceDir = _outputDirectoryService.GetWorkspaceDirectory(workspaceId);
        var filePath = Path.Combine(workspaceDir, FileName);
        
        if (!File.Exists(filePath) && !string.IsNullOrWhiteSpace(graphId))
        {
            // Fallback to graph-level for backward compatibility
            var graphDir = _outputDirectoryService.GetOutputDirectory(workspaceId, graphId);
            filePath = Path.Combine(graphDir, FileName);
        }
        
        if (!File.Exists(filePath))
            return null;

        var json = File.ReadAllText(filePath);
        return JsonSerializer.Deserialize<PersistedMeasureDependencies>(json, SerializerOptions);
    }
}












