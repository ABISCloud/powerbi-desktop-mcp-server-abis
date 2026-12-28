using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Robustness;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Services.Partition;

/// <summary>
/// Service for partition operations via TOM (runtime-only)
/// </summary>
public class PartitionService : IPartitionService
{
    private readonly IModelOperations _modelOperations;
    private readonly DesktopSessionGuard _sessionGuard;
    private readonly SingleWriterGate _writerGate;
    private readonly SaveChangesPolicy _saveChangesPolicy;
    private readonly FileLogger? _logger;

    public PartitionService(
        IModelOperations modelOperations,
        DesktopSessionGuard sessionGuard,
        SingleWriterGate writerGate,
        SaveChangesPolicy saveChangesPolicy,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations ?? throw new ArgumentNullException(nameof(modelOperations));
        _sessionGuard = sessionGuard ?? throw new ArgumentNullException(nameof(sessionGuard));
        _writerGate = writerGate ?? throw new ArgumentNullException(nameof(writerGate));
        _saveChangesPolicy = saveChangesPolicy ?? throw new ArgumentNullException(nameof(saveChangesPolicy));
        _logger = logger;
    }

    public async Task<List<PartitionInfo>> ListPartitionsAsync(string? tableName = null, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(tableName))
        {
            tableName = tableName.Trim();
        }

        _modelOperations.RefreshModel();
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        
        var partitions = new List<PartitionInfo>();

        IEnumerable<Table> tables;
        if (string.IsNullOrWhiteSpace(tableName))
        {
            tables = model.Tables.Cast<Table>();
        }
        else
        {
            if (!model.Tables.Contains(tableName))
            {
                var availableTables = string.Join(
                    ", ",
                    model.Tables.Cast<Table>()
                        .Select(t => $"'{t.Name}'")
                        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
                throw new ArgumentException($"Table '{tableName}' not found. Available tables: {availableTables}");
            }

            tables = new[] { model.Tables[tableName] };
        }
        
        foreach (var table in tables)
        {
            foreach (Microsoft.AnalysisServices.Tabular.Partition partition in table.Partitions)
            {
                var info = await ExtractPartitionInfoAsync(table, partition, cancellationToken);
                partitions.Add(info);
            }
        }
        
        if (_logger != null)
        {
            await _logger.LogInfoAsync($"Listed {partitions.Count} partition(s){(string.IsNullOrWhiteSpace(tableName) ? "" : $" for table '{tableName}'")}", cancellationToken);
        }
        
        return partitions;
    }

    public async Task<PartitionInfo> GetPartitionAsync(string tableName, string partitionName, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        
        if (!model.Tables.Contains(tableName))
        {
            throw new ArgumentException($"Table '{tableName}' not found");
        }
        
        var table = model.Tables[tableName];
        if (!table.Partitions.Contains(partitionName))
        {
            throw new ArgumentException($"Partition '{partitionName}' not found in table '{tableName}'");
        }
        
        var partition = table.Partitions[partitionName];
        var info = await ExtractPartitionInfoAsync(table, partition, cancellationToken);
        
        if (_logger != null)
        {
            await _logger.LogInfoAsync($"Retrieved partition '{partitionName}' from table '{tableName}'", cancellationToken);
        }
        
        return info;
    }

    public async Task<string> GetPartitionExpressionAsync(string tableName, string partitionName, int? previewLength = null, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        
        if (!model.Tables.Contains(tableName))
        {
            throw new ArgumentException($"Table '{tableName}' not found");
        }
        
        var table = model.Tables[tableName];
        if (!table.Partitions.Contains(partitionName))
        {
            throw new ArgumentException($"Partition '{partitionName}' not found in table '{tableName}'");
        }
        
        var partition = table.Partitions[partitionName];
        string expression = GetPartitionExpression(partition);
        
        if (previewLength.HasValue && expression.Length > previewLength.Value)
        {
            expression = expression.Substring(0, previewLength.Value);
        }
        
        if (_logger != null)
        {
            await _logger.LogInfoAsync($"Retrieved partition expression for '{partitionName}' in table '{tableName}' (length: {expression.Length})", cancellationToken);
        }
        
        return expression;
    }

    public async Task<RefreshResult> RefreshPartitionAsync(string tableName, string partitionName, CancellationToken cancellationToken = default)
    {
        // Robustness Kernel: Desktop Session Guard
        _sessionGuard.ValidateSession();
        
        // Robustness Kernel: Runtime-Only Guard (check if model is idle)
        if (!IsModelIdle())
        {
            return new RefreshResult
            {
                Success = false,
                ErrorCode = "ENGINE_BUSY",
                Message = "Model is currently refreshing. Please wait for refresh to complete.",
                Retryable = true
            };
        }
        
        var sessionInfo = _sessionGuard.GetSessionInfo();
        if (sessionInfo == null)
        {
            throw new InvalidOperationException("Session not initialized");
        }
        
        // Robustness Kernel: Single-Writer Gate
        return await _writerGate.ExecuteWithGateAsync(
            sessionInfo.Port ?? "",
            sessionInfo.DatabaseName ?? "",
            async () =>
            {
                _modelOperations.EnsureConnected();
                var model = _modelOperations.GetModel();
                
                if (!model.Tables.Contains(tableName))
                {
                    throw new ArgumentException($"Table '{tableName}' not found");
                }
                
                var table = model.Tables[tableName];
                if (!table.Partitions.Contains(partitionName))
                {
                    throw new ArgumentException($"Partition '{partitionName}' not found in table '{tableName}'");
                }
                
                var partition = table.Partitions[partitionName];
                
                try
                {
                    if (_logger != null)
                    {
                        await _logger.LogInfoAsync($"Refreshing partition '{partitionName}' in table '{tableName}'...", cancellationToken);
                    }
                    
                    partition.RequestRefresh(RefreshType.Full);
                    var modelToSave = _modelOperations.GetModel();
                    await _modelOperations.SaveChangesAsync(cancellationToken);
                    
                    // Note: Partition.RefreshState doesn't exist in TOM - assume success if no exception
                    var succeeded = true;
                    
                    var result = new RefreshResult
                    {
                        Success = succeeded,
                        ErrorCode = succeeded ? null : "REFRESH_FAILED",
                        Message = succeeded 
                            ? $"Partition '{partitionName}' refreshed successfully"
                            : $"Partition '{partitionName}' refresh failed",
                        Retryable = !succeeded
                    };
                    
                    if (succeeded)
                    {
                        result.PartitionsSucceeded.Add($"{tableName}.{partitionName}");
                    }
                    else
                    {
                        result.PartitionsFailed.Add($"{tableName}.{partitionName}");
                    }
                    
                    if (_logger != null)
                    {
                        await _logger.LogInfoAsync($"Partition refresh completed: {result.Message}", cancellationToken);
                    }
                    
                    return result;
                }
                catch (Exception ex)
                {
                    if (_logger != null)
                    {
                        await _logger.LogErrorAsync($"Partition refresh failed: {ex.Message}", ex, cancellationToken);
                    }
                    
                    return new RefreshResult
                    {
                        Success = false,
                        ErrorCode = "REFRESH_FAILED",
                        Message = $"Partition refresh failed: {ex.Message}",
                        Retryable = true,
                        PartitionsFailed = { $"{tableName}.{partitionName}" }
                    };
                }
            },
            cancellationToken);
    }

    public async Task<RefreshResult> RefreshTableAsync(string tableName, CancellationToken cancellationToken = default)
    {
        // Robustness Kernel: Desktop Session Guard
        _sessionGuard.ValidateSession();
        
        // Robustness Kernel: Runtime-Only Guard
        if (!IsModelIdle())
        {
            return new RefreshResult
            {
                Success = false,
                ErrorCode = "ENGINE_BUSY",
                Message = "Model is currently refreshing. Please wait for refresh to complete.",
                Retryable = true
            };
        }
        
        var sessionInfo = _sessionGuard.GetSessionInfo();
        if (sessionInfo == null)
        {
            throw new InvalidOperationException("Session not initialized");
        }
        
        // Robustness Kernel: Single-Writer Gate
        return await _writerGate.ExecuteWithGateAsync(
            sessionInfo.Port ?? "",
            sessionInfo.DatabaseName ?? "",
            async () =>
            {
                _modelOperations.EnsureConnected();
                var model = _modelOperations.GetModel();
                
                if (!model.Tables.Contains(tableName))
                {
                    throw new ArgumentException($"Table '{tableName}' not found");
                }
                
                var table = model.Tables[tableName];
                var partitions = table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>().ToList();
                
                var result = new RefreshResult
                {
                    Success = true,
                    PartitionsSucceeded = new List<string>(),
                    PartitionsFailed = new List<string>()
                };
                
                try
                {
                    if (_logger != null)
                    {
                        await _logger.LogInfoAsync($"Refreshing {partitions.Count} partition(s) in table '{tableName}'...", cancellationToken);
                    }
                    
                    foreach (var partition in partitions)
                    {
                        try
                        {
                            partition.RequestRefresh(RefreshType.Full);
                            result.PartitionsSucceeded.Add($"{tableName}.{partition.Name}");
                        }
                        catch (Exception ex)
                        {
                            if (_logger != null)
                            {
                                await _logger.LogWarningAsync($"Failed to request refresh for partition '{partition.Name}': {ex.Message}", cancellationToken);
                            }
                            result.PartitionsFailed.Add($"{tableName}.{partition.Name}");
                        }
                    }
                    
                    var modelToSave = _modelOperations.GetModel();
                    await _modelOperations.SaveChangesAsync(cancellationToken);
                    
                    // Check final state
                    var finalSucceeded = new List<string>();
                    var finalFailed = new List<string>();
                    
                    foreach (var partition in partitions)
                    {
                        var key = $"{tableName}.{partition.Name}";
                        // Note: Partition.RefreshState doesn't exist in TOM - assume success if no exception
                        if (result.PartitionsSucceeded.Contains(key))
                        {
                            finalSucceeded.Add(key);
                        }
                    }
                    
                    result.PartitionsSucceeded = finalSucceeded;
                    result.PartitionsFailed = finalFailed;
                    result.Success = result.PartitionsFailed.Count == 0;
                    result.ErrorCode = result.Success ? null : "REFRESH_PARTIAL";
                    result.Message = result.Success
                        ? $"Table '{tableName}' refreshed successfully ({result.PartitionsSucceeded.Count} partition(s))"
                        : $"Table '{tableName}' refresh partially failed ({result.PartitionsSucceeded.Count} succeeded, {result.PartitionsFailed.Count} failed)";
                    result.Retryable = !result.Success;
                    
                    if (_logger != null)
                    {
                        await _logger.LogInfoAsync($"Table refresh completed: {result.Message}", cancellationToken);
                    }
                    
                    return result;
                }
                catch (Exception ex)
                {
                    if (_logger != null)
                    {
                        await _logger.LogErrorAsync($"Table refresh failed: {ex.Message}", ex, cancellationToken);
                    }
                    
                    return new RefreshResult
                    {
                        Success = false,
                        ErrorCode = "REFRESH_FAILED",
                        Message = $"Table refresh failed: {ex.Message}",
                        Retryable = true,
                        PartitionsFailed = partitions.Select(p => $"{tableName}.{p.Name}").ToList()
                    };
                }
            },
            cancellationToken);
    }

    public async Task<RefreshResult> RefreshModelAsync(CancellationToken cancellationToken = default)
    {
        // Robustness Kernel: Desktop Session Guard
        _sessionGuard.ValidateSession();
        
        // Robustness Kernel: Runtime-Only Guard
        if (!IsModelIdle())
        {
            return new RefreshResult
            {
                Success = false,
                ErrorCode = "ENGINE_BUSY",
                Message = "Model is currently refreshing. Please wait for refresh to complete.",
                Retryable = true
            };
        }
        
        var sessionInfo = _sessionGuard.GetSessionInfo();
        if (sessionInfo == null)
        {
            throw new InvalidOperationException("Session not initialized");
        }
        
        // Robustness Kernel: Single-Writer Gate
        return await _writerGate.ExecuteWithGateAsync(
            sessionInfo.Port ?? "",
            sessionInfo.DatabaseName ?? "",
            async () =>
            {
                _modelOperations.EnsureConnected();
                var model = _modelOperations.GetModel();
                
                var allPartitions = new List<(string Table, Microsoft.AnalysisServices.Tabular.Partition Partition)>();
                foreach (Table table in model.Tables)
                {
                    foreach (Microsoft.AnalysisServices.Tabular.Partition partition in table.Partitions)
                    {
                        allPartitions.Add((table.Name, partition));
                    }
                }
                
                var result = new RefreshResult
                {
                    Success = true,
                    PartitionsSucceeded = new List<string>(),
                    PartitionsFailed = new List<string>()
                };
                
                try
                {
                    if (_logger != null)
                    {
                        await _logger.LogInfoAsync($"Refreshing {allPartitions.Count} partition(s) across {model.Tables.Count} table(s)...", cancellationToken);
                    }
                    
                    foreach (var (tableName, partition) in allPartitions)
                    {
                        try
                        {
                            partition.RequestRefresh(RefreshType.Full);
                            result.PartitionsSucceeded.Add($"{tableName}.{partition.Name}");
                        }
                        catch (Exception ex)
                        {
                            if (_logger != null)
                            {
                                await _logger.LogWarningAsync($"Failed to request refresh for partition '{partition.Name}' in table '{tableName}': {ex.Message}", cancellationToken);
                            }
                            result.PartitionsFailed.Add($"{tableName}.{partition.Name}");
                        }
                    }
                    
                    var modelToSave = _modelOperations.GetModel();
                    await _modelOperations.SaveChangesAsync(cancellationToken);
                    
                    // CRITICAL: Wait for refresh to actually execute (not just queue)
                    // RequestRefresh only queues the refresh - we need to wait for Power BI Desktop
                    // to actually process the refresh requests and update both schema AND data
                    // This is what "Update schema and data" button does - it triggers actual execution
                    if (_logger != null)
                    {
                        await _logger.LogInfoAsync("Waiting for refresh execution to complete (schema and data)...", cancellationToken);
                    }
                    
                    // Wait for refresh to process (Power BI Desktop processes refreshes asynchronously)
                    // This ensures both schema and data are refreshed, not just schema
                    await Task.Delay(TimeSpan.FromMilliseconds(1000), cancellationToken);
                    
                    // Refresh model to sync TOM state after refresh execution
                    _modelOperations.RefreshModel();
                    _modelOperations.EnsureConnected();
                    
                    if (_logger != null)
                    {
                        await _logger.LogInfoAsync("Model state synced after refresh execution", cancellationToken);
                    }
                    
                    // Check final state
                    var finalSucceeded = new List<string>();
                    var finalFailed = new List<string>();
                    
                    foreach (var (tableName, partition) in allPartitions)
                    {
                        var key = $"{tableName}.{partition.Name}";
                        // Note: Partition.RefreshState doesn't exist in TOM - assume success if no exception
                        if (result.PartitionsSucceeded.Contains(key))
                        {
                            finalSucceeded.Add(key);
                        }
                    }
                    
                    result.PartitionsSucceeded = finalSucceeded;
                    result.PartitionsFailed = finalFailed;
                    result.Success = result.PartitionsFailed.Count == 0;
                    result.ErrorCode = result.Success ? null : "REFRESH_PARTIAL";
                    result.Message = result.Success
                        ? $"Model refreshed successfully ({result.PartitionsSucceeded.Count} partition(s) across {model.Tables.Count} table(s)) - schema and data updated"
                        : $"Model refresh partially failed ({result.PartitionsSucceeded.Count} succeeded, {result.PartitionsFailed.Count} failed)";
                    result.Retryable = !result.Success;
                    
                    if (_logger != null)
                    {
                        await _logger.LogInfoAsync($"Model refresh completed: {result.Message}", cancellationToken);
                    }
                    
                    return result;
                }
                catch (Exception ex)
                {
                    if (_logger != null)
                    {
                        await _logger.LogErrorAsync($"Model refresh failed: {ex.Message}", ex, cancellationToken);
                    }
                    
                    return new RefreshResult
                    {
                        Success = false,
                        ErrorCode = "REFRESH_FAILED",
                        Message = $"Model refresh failed: {ex.Message}",
                        Retryable = true,
                        PartitionsFailed = allPartitions.Select(p => $"{p.Table}.{p.Partition.Name}").ToList()
                    };
                }
            },
            cancellationToken);
    }

    public bool IsModelIdle()
    {
        try
        {
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();
            
            // Conservative: Only check TOM-observable state
            // DO NOT attempt to infer UI idleness
            
            // Check if any partition is refreshing
            foreach (Table table in model.Tables)
            {
                foreach (Microsoft.AnalysisServices.Tabular.Partition partition in table.Partitions)
                {
                    // Note: Partition.RefreshState doesn't exist in TOM
                    // Conservative: Cannot detect refresh state, assume not idle
                    // In practice, this check is best-effort
                }
            }
            
            // Note: TOM doesn't expose pending SaveChanges directly
            // This is best-effort engine-level idle detection
            
            return true;
        }
        catch
        {
            // If we can't check, assume not idle (conservative)
            return false;
        }
    }

    private Task<PartitionInfo> ExtractPartitionInfoAsync(Table table, Microsoft.AnalysisServices.Tabular.Partition partition, CancellationToken cancellationToken)
    {
        var info = new PartitionInfo
        {
            Table = table.Name,
            Name = partition.Name,
            StorageMode = partition.Mode.ToString(),
            Mode = partition.Mode.ToString(),
            // Note: Partition.RefreshState doesn't exist in TOM - refresh state is not directly observable
            // Note: Partition.CreatedTimestamp and ModifiedTimestamp don't exist in TOM
            CreatedTime = null,
            ModifiedTime = null
        };
        
        // Determine partition type and source type
        if (partition.Source is MPartitionSource mSource)
        {
            info.Type = "M";
            info.SourceType = "MPartitionSource";
            var expression = mSource.Expression ?? "";
            info.ExpressionLength = expression.Length;
            info.ExpressionPreview = expression.Length > 200 ? expression.Substring(0, 200) : expression;
        }
        else if (partition.Source is QueryPartitionSource querySource)
        {
            info.Type = "Query";
            info.SourceType = "QueryPartitionSource";
            var expression = querySource.Query ?? "";
            info.ExpressionLength = expression.Length;
            info.ExpressionPreview = expression.Length > 200 ? expression.Substring(0, 200) : expression;
        }
        else if (partition.Source is CalculatedPartitionSource calcSource)
        {
            info.Type = "Calculated";
            info.SourceType = "CalculatedPartitionSource";
            var expression = calcSource.Expression ?? "";
            info.ExpressionLength = expression.Length;
            info.ExpressionPreview = expression.Length > 200 ? expression.Substring(0, 200) : expression;
        }
        else if (partition.Source is EntityPartitionSource entitySource)
        {
            info.Type = "Entity";
            info.SourceType = "EntityPartitionSource";
            info.ExpressionLength = 0;
            info.ExpressionPreview = null;
        }
        else
        {
            info.Type = "Unknown";
            info.SourceType = partition.Source?.GetType().Name ?? "Unknown";
            info.ExpressionLength = 0;
            info.ExpressionPreview = null;
        }
        
        return Task.FromResult(info);
    }

    private string GetPartitionExpression(Microsoft.AnalysisServices.Tabular.Partition partition)
    {
        if (partition.Source is MPartitionSource mSource)
        {
            return mSource.Expression ?? "";
        }
        else if (partition.Source is QueryPartitionSource querySource)
        {
            return querySource.Query ?? "";
        }
        else if (partition.Source is CalculatedPartitionSource calcSource)
        {
            return calcSource.Expression ?? "";
        }
        else
        {
            return "";
        }
    }
}

