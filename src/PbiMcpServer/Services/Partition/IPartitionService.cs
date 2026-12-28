using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Services.Partition;

/// <summary>
/// Service for partition operations via TOM (runtime-only)
/// </summary>
public interface IPartitionService
{
    /// <summary>
    /// Lists all partitions for a table or all tables
    /// </summary>
    Task<List<PartitionInfo>> ListPartitionsAsync(string? tableName = null, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Gets detailed metadata for a specific partition
    /// </summary>
    Task<PartitionInfo> GetPartitionAsync(string tableName, string partitionName, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Gets the full M expression for a partition (raw string, no parsing)
    /// </summary>
    Task<string> GetPartitionExpressionAsync(string tableName, string partitionName, int? previewLength = null, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Refreshes a specific partition
    /// </summary>
    Task<RefreshResult> RefreshPartitionAsync(string tableName, string partitionName, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Refreshes all partitions in a table
    /// </summary>
    Task<RefreshResult> RefreshTableAsync(string tableName, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Refreshes all tables in the model (full model refresh)
    /// </summary>
    Task<RefreshResult> RefreshModelAsync(CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Checks if model is idle (conservative: TOM-observable idle only)
    /// </summary>
    bool IsModelIdle();
}

/// <summary>
/// Partition metadata information
/// </summary>
public class PartitionInfo
{
    public string Table { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty; // "M", "Query", "Calculated", "Entity"
    public string StorageMode { get; set; } = string.Empty; // "Import", "DirectQuery", "Dual"
    public string Mode { get; set; } = string.Empty; // "Import", "DirectQuery"
    public string SourceType { get; set; } = string.Empty; // "MPartitionSource", "QueryPartitionSource", etc.
    public string? ExpressionPreview { get; set; }
    public int ExpressionLength { get; set; }
    public DateTime? CreatedTime { get; set; }
    public DateTime? ModifiedTime { get; set; }
    // Note: Partition.RefreshState doesn't exist in TOM - refresh state is not directly observable
}

/// <summary>
/// Refresh operation result
/// </summary>
public class RefreshResult
{
    public bool Success { get; set; }
    public string? ErrorCode { get; set; }
    public List<string> PartitionsSucceeded { get; set; } = new();
    public List<string> PartitionsFailed { get; set; } = new();
    public string Message { get; set; } = string.Empty;
    public bool Retryable { get; set; }
}

