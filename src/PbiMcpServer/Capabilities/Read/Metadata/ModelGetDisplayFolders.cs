using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// get_display_folders tool - Returns the entire display folder tree from the model
/// </summary>
public class ModelGetDisplayFolders : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelGetDisplayFolders(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.getDisplayFolders";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Getting display folders from Power BI model...", cancellationToken);

            var metadata = _metadataProvider.GetModelMetadata();
            
            // Group measures by display folder
            var folders = new Dictionary<string, List<string>>();
            
            foreach (var table in metadata.Tables)
            {
                foreach (var measure in table.Measures)
                {
                    var folder = measure.DisplayFolder ?? "Root";
                    if (!folders.ContainsKey(folder))
                    {
                        folders[folder] = new List<string>();
                    }
                    folders[folder].Add(measure.Name);
                }
            }

            var result = new
            {
                folders = folders
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Found {folders.Count} display folder(s)", cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to get display folders: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to get display folders: {ex.Message}", ex);
        }
    }
}
































