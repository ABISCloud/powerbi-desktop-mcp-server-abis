using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Metadata;

/// <summary>
/// Coordinates metadata snapshot operations across services
/// Alpha: Simplified coordination (no versioning)
/// </summary>
public class ModelMetadataCoordinator
{
    private readonly ModelBimSerializationService _serializer;
    private readonly ModelKeyResolverService _keyResolver;
    private readonly ModelMetadataStorageService _storage;
    private readonly FileLogger? _logger;

    public ModelMetadataCoordinator(
        ModelBimSerializationService serializer,
        ModelKeyResolverService keyResolver,
        ModelMetadataStorageService storage,
        FileLogger? logger = null)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _keyResolver = keyResolver ?? throw new ArgumentNullException(nameof(keyResolver));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _logger = logger;
    }

    /// <summary>
    /// Creates a snapshot of the model and/or report metadata
    /// Alpha: Simplified (no versioning, no diff detection)
    /// </summary>
    public async Task<SnapshotResult> CreateSnapshotAsync(
        Model tomModel,
        JsonDocument? reportJson,
        string? pbixPath,
        SnapshotOptions options,
        CancellationToken cancellationToken = default)
    {
        if (tomModel == null)
            throw new ArgumentNullException(nameof(tomModel));

        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Creating metadata snapshot...", cancellationToken);

            // 1. Resolve model key
            var modelKey = await _keyResolver.ResolveModelKeyAsync(tomModel, pbixPath, cancellationToken);

            // 2. Serialize model to ABIS BIM
            var abisBim = await _serializer.SerializeModelToAbisBimAsync(tomModel, cancellationToken);

            // 3. Extract metadata
            var metadata = _serializer.ExtractMetadata(abisBim);

            // 4. Save ABIS BIM
            await _storage.SaveAbisBimAsync(abisBim, modelKey, cancellationToken);

            // 5. Save report.json if requested and provided
            string? reportJsonPath = null;
            if (options.IncludeReport && reportJson != null)
            {
                await _storage.SaveReportJsonAsync(reportJson, modelKey, cancellationToken);
                reportJsonPath = _storage.GetReportJsonPath(modelKey);
            }

            // 6. Save metadata registry entry
            var metadataInfo = new ModelMetadataInfo
            {
                ModelKey = modelKey,
                LastUpdated = DateTime.UtcNow,
                TableCount = metadata.TableCount,
                RelationshipCount = metadata.RelationshipCount,
                MeasureCount = metadata.MeasureCount
            };

            await _storage.SaveMetadataAsync(metadataInfo, modelKey, cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Snapshot created successfully for model key: {modelKey}", cancellationToken);

            return new SnapshotResult
            {
                Success = true,
                ModelKey = modelKey,
                AbisBimPath = _storage.GetAbisBimPath(modelKey),
                ReportJsonPath = reportJsonPath,
                MetadataPath = _storage.GetMetadataPath(modelKey),
                Metadata = metadataInfo,
                Versioned = false // Alpha: no versioning
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Error creating snapshot: {ex.Message}", ex, cancellationToken);
            
            return new SnapshotResult
            {
                Success = false,
                Error = ex.Message,
                ErrorCode = "SNAPSHOT_FAILED"
            };
        }
    }

    /// <summary>
    /// Loads snapshot data from storage
    /// </summary>
    public async Task<SnapshotData?> LoadSnapshotAsync(string modelKey, CancellationToken cancellationToken = default)
    {
        try
        {
            var abisBim = await _storage.LoadAbisBimAsync(modelKey, cancellationToken);
            var reportJson = await _storage.LoadReportJsonAsync(modelKey, cancellationToken);
            var metadata = await _storage.LoadMetadataAsync(modelKey, cancellationToken);

            if (abisBim == null && reportJson == null && metadata == null)
                return null;

            return new SnapshotData
            {
                ModelKey = modelKey,
                AbisBim = abisBim,
                ReportJson = reportJson,
                Metadata = metadata
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Error loading snapshot: {ex.Message}", ex, cancellationToken);
            return null;
        }
    }
}

/// <summary>
/// Options for snapshot creation
/// </summary>
public class SnapshotOptions
{
    public bool IncludeReport { get; set; }
    public bool IncludeHistory { get; set; } // Alpha: always ignored (always false)
}

/// <summary>
/// Result of snapshot creation
/// </summary>
public class SnapshotResult
{
    public bool Success { get; set; }
    public string? ModelKey { get; set; }
    public string? AbisBimPath { get; set; }
    public string? ReportJsonPath { get; set; }
    public string? MetadataPath { get; set; }
    public ModelMetadataInfo? Metadata { get; set; }
    public bool Versioned { get; set; } // Alpha: always false
    public string? VersionPath { get; set; } // Alpha: always null
    public string? Error { get; set; }
    public string? ErrorCode { get; set; }
}

/// <summary>
/// Snapshot data loaded from storage
/// </summary>
public class SnapshotData
{
    public string ModelKey { get; set; } = string.Empty;
    public JsonDocument? AbisBim { get; set; }
    public JsonDocument? ReportJson { get; set; }
    public ModelMetadataInfo? Metadata { get; set; }
}

