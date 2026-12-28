using System.Text.Json;
using System.IO;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Metadata;

/// <summary>
/// Service for storing and retrieving model metadata files
/// Alpha: Basic file I/O operations (no versioning)
/// </summary>
public class ModelMetadataStorageService
{
    private readonly FileLogger? _logger;

    public ModelMetadataStorageService(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Gets the base storage path for the registry
    /// </summary>
    private string GetStorageBasePath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "ABIS", "PowerBI", "Registry");
    }

    /// <summary>
    /// Gets the storage path for a specific model key
    /// </summary>
    public string GetStoragePath(string modelKey)
    {
        if (string.IsNullOrEmpty(modelKey))
            throw new ArgumentException("Model key cannot be null or empty", nameof(modelKey));
        
        var basePath = GetStorageBasePath();
        return Path.Combine(basePath, modelKey);
    }

    /// <summary>
    /// Gets the path for model.bim file
    /// </summary>
    public string GetAbisBimPath(string modelKey)
    {
        return Path.Combine(GetStoragePath(modelKey), "model.bim");
    }

    /// <summary>
    /// Gets the path for report.json file
    /// </summary>
    public string GetReportJsonPath(string modelKey)
    {
        return Path.Combine(GetStoragePath(modelKey), "report.json");
    }

    /// <summary>
    /// Gets the path for metadata.json file
    /// </summary>
    public string GetMetadataPath(string modelKey)
    {
        return Path.Combine(GetStoragePath(modelKey), "metadata.json");
    }

    /// <summary>
    /// Ensures the storage directory exists for a model key
    /// </summary>
    private void EnsureStorageDirectory(string modelKey)
    {
        var storagePath = GetStoragePath(modelKey);
        if (!Directory.Exists(storagePath))
        {
            Directory.CreateDirectory(storagePath);
        }
    }

    /// <summary>
    /// Saves ABIS BIM to storage (atomic write)
    /// </summary>
    public async Task SaveAbisBimAsync(JsonDocument abisBim, string modelKey, CancellationToken cancellationToken = default)
    {
        if (abisBim == null)
            throw new ArgumentNullException(nameof(abisBim));
        
        EnsureStorageDirectory(modelKey);
        var filePath = GetAbisBimPath(modelKey);
        var tempPath = filePath + ".tmp";
        
        try
        {
            // Write to temp file first (atomic write)
            var jsonText = abisBim.RootElement.GetRawText();
            
            // Validate JSON is not empty
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                throw new InvalidOperationException("Cannot save empty BIM JSON. Serialization may have failed.");
            }
            
            await File.WriteAllTextAsync(tempPath, jsonText, cancellationToken);
            
            // Verify temp file was written
            var tempFileInfo = new FileInfo(tempPath);
            if (tempFileInfo.Length == 0)
            {
                throw new InvalidOperationException($"Temp file was created but is empty. JSON length: {jsonText.Length}");
            }
            
            // Atomic move
            File.Move(tempPath, filePath, overwrite: true);
            
            if (_logger != null)
                await _logger.LogInfoAsync($"Saved ABIS BIM to: {filePath} ({tempFileInfo.Length} bytes)", cancellationToken);
        }
        catch (Exception ex)
        {
            // Clean up temp file if it exists
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch { }
            
            if (_logger != null)
                await _logger.LogErrorAsync($"Error saving ABIS BIM: {ex.Message}", ex, cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Loads ABIS BIM from storage
    /// </summary>
    public async Task<JsonDocument?> LoadAbisBimAsync(string modelKey, CancellationToken cancellationToken = default)
    {
        var filePath = GetAbisBimPath(modelKey);
        
        if (!File.Exists(filePath))
            return null;
        
        try
        {
            var jsonText = await File.ReadAllTextAsync(filePath, cancellationToken);
            return JsonDocument.Parse(jsonText);
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Error loading ABIS BIM: {ex.Message}", ex, cancellationToken);
            return null;
        }
    }

    /// <summary>
    /// Saves report.json to storage (atomic write)
    /// </summary>
    public async Task SaveReportJsonAsync(JsonDocument reportJson, string modelKey, CancellationToken cancellationToken = default)
    {
        if (reportJson == null)
            throw new ArgumentNullException(nameof(reportJson));
        
        EnsureStorageDirectory(modelKey);
        var filePath = GetReportJsonPath(modelKey);
        var tempPath = filePath + ".tmp";
        
        try
        {
            // Write to temp file first (atomic write)
            var jsonText = reportJson.RootElement.GetRawText();
            await File.WriteAllTextAsync(tempPath, jsonText, cancellationToken);
            
            // Atomic move
            File.Move(tempPath, filePath, overwrite: true);
            
            if (_logger != null)
                await _logger.LogInfoAsync($"Saved report.json to: {filePath}", cancellationToken);
        }
        catch (Exception ex)
        {
            // Clean up temp file if it exists
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch { }
            
            if (_logger != null)
                await _logger.LogErrorAsync($"Error saving report.json: {ex.Message}", ex, cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Loads report.json from storage
    /// </summary>
    public async Task<JsonDocument?> LoadReportJsonAsync(string modelKey, CancellationToken cancellationToken = default)
    {
        var filePath = GetReportJsonPath(modelKey);
        
        if (!File.Exists(filePath))
            return null;
        
        try
        {
            var jsonText = await File.ReadAllTextAsync(filePath, cancellationToken);
            return JsonDocument.Parse(jsonText);
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Error loading report.json: {ex.Message}", ex, cancellationToken);
            return null;
        }
    }

    /// <summary>
    /// Saves metadata.json to storage (atomic write)
    /// </summary>
    public async Task SaveMetadataAsync(ModelMetadataInfo metadata, string modelKey, CancellationToken cancellationToken = default)
    {
        if (metadata == null)
            throw new ArgumentNullException(nameof(metadata));
        
        EnsureStorageDirectory(modelKey);
        var filePath = GetMetadataPath(modelKey);
        var tempPath = filePath + ".tmp";
        
        try
        {
            var options = new JsonSerializerOptions(System.Text.Json.JsonSerializerOptions.Default)
            { 
                WriteIndented = true
            };
            var jsonText = JsonSerializer.Serialize(metadata, options);
            
            // Write to temp file first (atomic write)
            await File.WriteAllTextAsync(tempPath, jsonText, cancellationToken);
            
            // Atomic move
            File.Move(tempPath, filePath, overwrite: true);
            
            if (_logger != null)
                await _logger.LogInfoAsync($"Saved metadata.json to: {filePath}", cancellationToken);
        }
        catch (Exception ex)
        {
            // Clean up temp file if it exists
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch { }
            
            if (_logger != null)
                await _logger.LogErrorAsync($"Error saving metadata.json: {ex.Message}", ex, cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Loads metadata.json from storage
    /// </summary>
    public async Task<ModelMetadataInfo?> LoadMetadataAsync(string modelKey, CancellationToken cancellationToken = default)
    {
        var filePath = GetMetadataPath(modelKey);
        
        if (!File.Exists(filePath))
            return null;
        
        try
        {
            var jsonText = await File.ReadAllTextAsync(filePath, cancellationToken);
            return JsonSerializer.Deserialize<ModelMetadataInfo>(jsonText);
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Error loading metadata.json: {ex.Message}", ex, cancellationToken);
            return null;
        }
    }
}

/// <summary>
/// Basic metadata information (Alpha: minimal fields)
/// </summary>
public class ModelMetadataInfo
{
    public string ModelKey { get; set; } = string.Empty;
    public DateTime LastUpdated { get; set; }
    public int TableCount { get; set; }
    public int RelationshipCount { get; set; }
    public int MeasureCount { get; set; }
}

