using System.Reflection;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Metadata;

/// <summary>
/// Provides model metadata extraction from TOM
/// </summary>
public class TomMetadataProvider
{
    private readonly TomConnectionManager _connectionManager;
    private readonly PortDiscoveryService? _portDiscovery;
    private readonly FileLogger? _logger;
    
    // Metadata cache with 30-second TTL
    private ModelMetadata? _cachedMetadata;
    private DateTime _cacheTime = DateTime.MinValue;
    private readonly TimeSpan _cacheTtl = TimeSpan.FromSeconds(30);
    private readonly object _cacheLock = new();

    public TomMetadataProvider(TomConnectionManager connectionManager, PortDiscoveryService? portDiscovery = null, FileLogger? logger = null)
    {
        _connectionManager = connectionManager;
        _portDiscovery = portDiscovery;
        _logger = logger;
    }
    
    /// <summary>
    /// Invalidates the metadata cache. Should be called after write operations.
    /// </summary>
    public void InvalidateCache()
    {
        lock (_cacheLock)
        {
            _cachedMetadata = null;
            _cacheTime = DateTime.MinValue;
        }
    }

    /// <summary>
    /// Gets comprehensive model metadata
    /// </summary>
    /// <param name="databaseName">Optional database name</param>
    /// <param name="forceRefresh">If true, bypasses cache and fetches fresh metadata</param>
    public virtual ModelMetadata GetModelMetadata(string? databaseName = null, bool forceRefresh = false)
    {
        // Check cache first (unless forceRefresh is true)
        if (!forceRefresh)
        {
            lock (_cacheLock)
            {
                if (_cachedMetadata != null && (DateTime.UtcNow - _cacheTime) < _cacheTtl)
                {
                    return _cachedMetadata;
                }
            }
        }
        
        // Fetch metadata (TomConnectionManager handles auto-reconnect internally)
        var metadata = GetModelMetadataInternal(databaseName);
        
        // Update cache
        lock (_cacheLock)
        {
            _cachedMetadata = metadata;
            _cacheTime = DateTime.UtcNow;
        }
        
        return metadata;
    }

    private ModelMetadata GetModelMetadataInternal(string? databaseName)
    {
        // If no database name provided, try to get the first available database
        Database? db = null;
        if (string.IsNullOrEmpty(databaseName))
        {
            var server = _connectionManager.GetServer();
            db = server.Databases.Cast<Database>().FirstOrDefault();
            if (db == null)
                throw new InvalidOperationException("No databases found. Ensure Power BI Desktop has a model open.");
            databaseName = db.Name;
        }
        else
        {
            db = _connectionManager.GetDatabase(databaseName);
            if (db == null)
            {
                // If "Model" not found, try to get the first available database
                var server = _connectionManager.GetServer();
                db = server.Databases.Cast<Database>().FirstOrDefault();
                if (db == null)
                    throw new InvalidOperationException($"Database '{databaseName}' not found and no other databases available.");
                databaseName = db.Name;
            }
        }

        return new ModelMetadata
        {
            Name = db.Name,
            Created = db.CreatedTimestamp,
            LastProcessed = db.LastProcessed,
            Tables = db.Model.Tables.Cast<Table>()
                .Select(table => new TableMetadata
                {
                    Name = table.Name,
                    Description = table.Description,
                    IsHidden = table.IsHidden,
                    Columns = table.Columns.Cast<Column>()
                        .Select(col => new ColumnMetadata
                        {
                            Name = col.Name,
                            DataType = col.DataType.ToString(),
                            IsKey = col.IsKey,
                            IsHidden = col.IsHidden,
                            SortByColumn = col.SortByColumn?.Name,
                            Description = col.Description,
                            Expression = col is CalculatedColumn calcCol ? calcCol.Expression : null
                        }).ToList(),
                    Measures = table.Measures.Cast<Measure>()
                        .Select(measure => new MeasureMetadata
                        {
                            Name = measure.Name,
                            Expression = measure.Expression,
                            FormatString = measure.FormatString,
                            DisplayFolder = measure.DisplayFolder,
                            IsHidden = measure.IsHidden,
                            Description = measure.Description
                        }).ToList(),
                    Partitions = table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>()
                        .Select(part => new PartitionMetadata
                        {
                            Name = part.Name,
                            SourceType = part.Source?.GetType().Name,
                            Mode = part.Mode.ToString(),
                            DataView = part.DataView.ToString(),
                            MExpression = ExtractMExpression(part)
                        }).ToList(),
                    Lineage = ExtractLineage(table)
                }).ToList(),
            Relationships = db.Model.Relationships.Cast<SingleColumnRelationship>()
                .Select(rel => new RelationshipMetadata
                {
                    Name = rel.Name,
                    FromTable = rel.FromTable?.Name,
                    FromColumn = rel.FromColumn?.Name,
                    ToTable = rel.ToTable?.Name,
                    ToColumn = rel.ToColumn?.Name,
                    IsActive = rel.IsActive,
                    CrossFilterDirection = ExtractCrossFilterDirection(rel)
                }).ToList()
        };
    }

    /// <summary>
    /// Gets server and database information
    /// </summary>
    public virtual ServerInfo GetServerInfo()
    {
        try
        {
            return GetServerInfoInternal();
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Connection string not set") || ex.Message.Contains("not connected"))
        {
            // Connection failed - return disconnected state
            if (_logger != null)
                _ = _logger.LogWarningAsync($"Cannot get server info: {ex.Message}");
            
            return new ServerInfo
            {
                Server = _connectionManager.ConnectionString ?? "not connected",
                Databases = new List<string>(),
                Connected = false
            };
        }
        catch (Exception ex)
        {
            // Other connection errors
            if (_logger != null)
                _ = _logger.LogErrorAsync($"Error getting server info: {ex.Message}", ex);
            
            return new ServerInfo
            {
                Server = _connectionManager.ConnectionString ?? "error",
                Databases = new List<string>(),
                Connected = false
            };
        }
    }

    private ServerInfo GetServerInfoInternal()
    {
        // Check if connection string is set
        if (string.IsNullOrEmpty(_connectionManager.ConnectionString))
        {
            return new ServerInfo
            {
                Server = "not connected",
                Databases = new List<string>(),
                Connected = false
            };
        }

        var server = _connectionManager.GetServer();
        var databases = server.Databases.Cast<Database>()
            .Select(db => db.Name)
            .ToList();

        return new ServerInfo
        {
            Server = _connectionManager.ConnectionString ?? "unknown",
            Databases = databases,
            Connected = server.Connected
        };
    }

    private List<string> ExtractLineage(Table table)
    {
        var lineage = new List<string>();
        
        // Extract partition sources as lineage
        foreach (var partition in table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
        {
            if (partition.Source != null)
            {
                var sourceType = partition.Source.GetType().Name;
                lineage.Add($"{sourceType}.{table.Name}");
            }
        }

        return lineage;
    }

    /// <summary>
    /// Extracts cross-filter direction from a relationship
    /// </summary>
    private string? ExtractCrossFilterDirection(SingleColumnRelationship relationship)
    {
        try
        {
            // Try to get CrossFilterDirection property via reflection
            // The property name may vary by TOM version
            var relType = relationship.GetType();
            var crossFilterProp = relType.GetProperty("CrossFilterDirection");
            if (crossFilterProp != null)
            {
                var value = crossFilterProp.GetValue(relationship);
                return value?.ToString();
            }
            
            // Alternative property names
            var filterDirectionProp = relType.GetProperty("FilterDirection");
            if (filterDirectionProp != null)
            {
                var value = filterDirectionProp.GetValue(relationship);
                return value?.ToString();
            }
            
            // If not available, return null
            return null;
        }
        catch
        {
            // If extraction fails, return null
            return null;
        }
    }

    /// <summary>
    /// Extracts Power Query M expression from a partition
    /// </summary>
    private string? ExtractMExpression(Microsoft.AnalysisServices.Tabular.Partition partition)
    {
        try
        {
            // Try to get M expression from partition source
            // Note: TOM API may not always expose M expressions directly
            // This is a best-effort extraction
            if (partition.Source != null)
            {
                var sourceType = partition.Source.GetType();
                
                // Check if it's an M partition source
                if (sourceType.Name == "MPartitionSource" || sourceType.Name.Contains("M"))
                {
                    // Try to get Expression property via reflection
                    var expressionProp = sourceType.GetProperty("Expression");
                    if (expressionProp != null)
                    {
                        var expression = expressionProp.GetValue(partition.Source) as string;
                        if (!string.IsNullOrWhiteSpace(expression))
                        {
                            return expression;
                        }
                    }
                }
            }
            
            // For other source types, we may not have direct M expression access
            return null;
        }
        catch
        {
            // If extraction fails, return null
            return null;
        }
    }
}

public class ServerInfo
{
    public string Server { get; set; } = string.Empty;
    public List<string> Databases { get; set; } = new();
    public bool Connected { get; set; }
}

