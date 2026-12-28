using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Robustness;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Rules;
using System.Net.Sockets;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Implementation of IModelOperations for centralized write operations
/// </summary>
public class ModelOperationsService : IModelOperations
{
    private readonly TomConnectionManager _connectionManager;
    private readonly PortDiscoveryService? _portDiscovery;
    private readonly FileLogger? _logger;
    private readonly TomMetadataProvider? _metadataProvider;
    
    // Robustness Kernel components
    private readonly DesktopSessionGuard _sessionGuard;
    private readonly SingleWriterGate _writerGate;
    private readonly SaveChangesPolicy _saveChangesPolicy;
    
    // ABIS Rules Integration: Model Health State + Write Lease
    private readonly ModelHealthStateService? _healthStateService;
    private readonly WriteLeaseService? _writeLeaseService;
    
    private Model? _model;
    private string? _connectedDatabaseName;
    private string? _connectedDatabaseId;

    // Explicit (transaction_begin-style) server transaction state — see IModelOperations doc comments.
    private bool _externalTransactionActive;
    private bool _externalTransactionPoisoned;

    public bool ExternalTransactionPoisoned => _externalTransactionPoisoned;

    public void SetExternalTransactionActive(bool active)
    {
        _externalTransactionActive = active;
        _externalTransactionPoisoned = false;
    }

    public ModelOperationsService(
        TomConnectionManager connectionManager,
        PortDiscoveryService? portDiscovery = null,
        FileLogger? logger = null,
        ModelHealthStateService? healthStateService = null,
        WriteLeaseService? writeLeaseService = null,
        TomMetadataProvider? metadataProvider = null)
    {
        _connectionManager = connectionManager;
        _portDiscovery = portDiscovery;
        _logger = logger;
        _metadataProvider = metadataProvider;
        
        // Note: IdleModelFence removed - replaced with robustness kernel (DesktopSessionGuard, SingleWriterGate, SaveChangesPolicy)
        // Note: ModelOperationScheduler removed - replaced with SingleWriterGate in robustness kernel
        
        // Initialize Robustness Kernel components
        _sessionGuard = new DesktopSessionGuard(connectionManager, logger);
        _writerGate = new SingleWriterGate(logger);
        _saveChangesPolicy = new SaveChangesPolicy(logger);
        
        // Initialize ABIS Rules Integration components
        _healthStateService = healthStateService;
        _writeLeaseService = writeLeaseService;
    }

    public Model GetModel()
    {
        EnsureConnected();
        return _model!;
    }

    // Note: GetIdleFence() removed - IdleModelFence replaced with robustness kernel

    public void EnsureConnected()
    {
        try
        {
            // Always get a fresh server reference to ensure connection
            // GetServer() handles reconnection automatically if needed
            var server = _connectionManager.GetServer();
            
            if (!server.Connected)
            {
                throw new InvalidOperationException("Server is not connected. Please ensure Power BI Desktop is running and connected.");
            }
            
            // Check if we need to refresh the model
            // Refresh if model is null or if we suspect the connection was lost
            bool needsRefresh = _model == null;
            
            if (_model != null)
            {
                // Try to access a model property to verify the connection is still valid
                // If the connection was lost, this will throw or the model will be invalid
                try
                {
                    // Access a simple property to verify the model is still accessible
                    _ = _model.Database.Name;
                }
                catch
                {
                    // Model is no longer valid, need to refresh
                    needsRefresh = true;
                }
            }
            
            if (needsRefresh)
            {
                var database = server.Databases[0]; // Power BI Desktop always has one database
                
                // CRITICAL: Verify we're connected to the expected model
                if (_connectedDatabaseName != null && database.Name != _connectedDatabaseName)
                {
                    var warning = $"WARNING: Model changed! Expected '{_connectedDatabaseName}', but connected to '{database.Name}'. " +
                                 "This may cause operations to fail or operate on the wrong model.";
                    
                    if (_logger != null)
                        _ = _logger.LogWarningAsync(warning);
                }
                
                // Track the connected model
                _connectedDatabaseName = database.Name;
                _connectedDatabaseId = database.ID; // Use ID for more reliable verification
                _model = database.Model;
                
                if (_logger != null)
                    _ = _logger.LogInfoAsync($"Model instance retrieved: Database='{database.Name}', ID='{database.ID}'");
                
                // Capture session for Desktop Session Guard (Robustness Kernel)
                _sessionGuard.CaptureSession();
                
                // CRITICAL: Perform startup sanitization to repair any corrupted model state
                // This prevents TOM internal consistency exceptions (object-map divergence)
                // Must run immediately after model connection to ensure first operation doesn't fail
                var startupFixes = ModelSanitizer.SanitizeModel(_model, _logger);
                if (startupFixes > 0 && _logger != null)
                {
                    _ = _logger.LogInfoAsync(
                        $"ModelSanitizer: Startup sanitization applied {startupFixes} fixes to ensure model consistency before first operation.");
                }
            }
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Connection string not set") || ex.Message.Contains("not connected"))
        {
            // Connection failed - try to auto-reconnect
            if (_portDiscovery != null)
            {
                if (_logger != null)
                    _ = _logger.LogInfoAsync("Connection failed, attempting auto-reconnect via port discovery...");
                
                try
                {
                    // Try to auto-discover and reconnect
                    var discoveredPort = _portDiscovery.DiscoverPort();
                    if (!string.IsNullOrEmpty(discoveredPort))
                    {
                        // Normalize server string (add localhost: if just port number)
                        var server = discoveredPort.Contains(':') ? discoveredPort : $"localhost:{discoveredPort}";
                        
                        // Update connection string
                        _connectionManager.ConnectionString = server;
                        
                        // Test connection
                        if (_connectionManager.TestConnection())
                        {
                            if (_logger != null)
                                _ = _logger.LogInfoAsync($"Auto-reconnected successfully to {server}");
                            
                            // Clear cached model and retry
                            _model = null;
                            
                            // Retry the connection
                            var serverRetry = _connectionManager.GetServer();
                            if (!serverRetry.Connected)
                            {
                                throw new InvalidOperationException("Server is not connected after auto-reconnect. Please ensure Power BI Desktop is running and connected.");
                            }
                            
                            var database = serverRetry.Databases[0];
                            
                            // Track the reconnected model
                            _connectedDatabaseName = database.Name;
                            _connectedDatabaseId = database.ID;
                            _model = database.Model;
                            
                            if (_logger != null)
                                _ = _logger.LogInfoAsync($"Model instance retrieved after auto-reconnect: Database='{database.Name}', ID='{database.ID}'");
                            
                            // CRITICAL: Perform startup sanitization after reconnection
                            var reconnectFixes = ModelSanitizer.SanitizeModel(_model, _logger);
                            if (reconnectFixes > 0 && _logger != null)
                            {
                                _ = _logger.LogInfoAsync(
                                    $"ModelSanitizer: Post-reconnect sanitization applied {reconnectFixes} fixes to ensure model consistency.");
                            }
                            
                            return; // Success - exit early
                        }
                        else
                        {
                            if (_logger != null)
                                _ = _logger.LogWarningAsync($"Auto-reconnect to {server} failed - connection test returned false");
                        }
                    }
                    else
                    {
                        if (_logger != null)
                            _ = _logger.LogWarningAsync("Auto-reconnect failed - no Power BI Desktop instance found");
                    }
                }
                catch (Exception reconnectEx)
                {
                    if (_logger != null)
                        _ = _logger.LogErrorAsync($"Auto-reconnect attempt failed: {reconnectEx.Message}", reconnectEx);
                    // Fall through to throw original error
                }
            }
            
            // Auto-reconnect failed or not available - fail hard with original error
            throw;
        }
    }

    /// <summary>
    /// SaveChanges with Robustness Kernel + ABIS Rules Integration
    /// Desktop Session Guard, Write Lease, SaveChanges Policy, Model Health State tracking
    /// Note: NO RETRIES - Single-shot operations only (retries deepen corruption)
    /// </summary>
    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnsureConnected();
        
        // Get session info for Robustness Kernel
        var port = _connectionManager.ConnectionString ?? throw new InvalidOperationException("Connection string not set");
        var databaseName = _connectedDatabaseName ?? throw new InvalidOperationException("Database name not set");
        
        // ABIS Rules Integration: Use Write Lease Service (replaces SingleWriterGate for write operations)
        // WriteLeaseService provides single global lock with reject-on-contention model
        if (_writeLeaseService != null)
        {
            await _writeLeaseService.ExecuteWithLeaseAsync("SaveChanges", async (ct) =>
            {
                await ExecuteSaveChangesInternalAsync(ct);
            }, cancellationToken);
        }
        else
        {
            // Fallback to SingleWriterGate if WriteLeaseService not available
        await _writerGate.ExecuteWithGateAsync(port, databaseName, async () =>
            {
                await ExecuteSaveChangesInternalAsync(cancellationToken);
            }, cancellationToken);
        }
    }
    
    /// <summary>
    /// Internal SaveChanges implementation (shared by both WriteLeaseService and SingleWriterGate paths)
    /// </summary>
    private async Task ExecuteSaveChangesInternalAsync(CancellationToken cancellationToken)
        {
            // A failed write inside the active explicit transaction leaves it unusable — block further
            // writes with a clear, actionable error instead of letting them fail with the engine's
            // cryptic "base version must not be negative" message.
            if (_externalTransactionPoisoned)
            {
                throw new InvalidOperationException(
                    "A previous write inside the active transaction failed, leaving the transaction unusable. " +
                    "Call transaction_rollback to discard the transaction, then retry the operations in a new one.");
            }

            // Validate session before write (Desktop Session Guard)
            _sessionGuard.ValidateSession();
            
            // Refresh model before save to ensure fresh connection
            RefreshModel();
            EnsureConnected();
            
            // Heal the model BEFORE attempting any save
            // This ensures all model invariants are satisfied to prevent TOM internal consistency exceptions
            // Fixes: SourceColumn on calculated table columns, partition metadata, orphaned references
            ModelSanitizer.SanitizeModel(_model!, _logger);
            
        // Execute SaveChanges - NO RETRIES (single-shot only)
        // SaveChangesPolicy.ExecuteWithRetryAsync is kept for compatibility but should not retry
        // ABIS Rules: Retries deepen corruption, so we use single-shot approach
        Exception? saveException = null;
        try
        {
            _model!.SaveChanges();
            
            // Invalidate metadata cache after successful save
            _metadataProvider?.InvalidateCache();
            
            // Success - record success in health state
            if (_healthStateService != null)
            {
                await _healthStateService.RecordOperationSuccessAsync("SaveChanges", cancellationToken);
            }
            
            if (_logger != null)
                await _logger.LogInfoAsync($"Model changes saved successfully", cancellationToken);
        }
        catch (Exception ex)
            {
            saveException = ex;

            // Collect diagnostics while the dirty model is still in hand - the recovery below discards it.
            // Diagnostics must never mask the real failure, so swallow anything that goes wrong here.
            IReadOnlyList<string>? danglingReferences = null;
            try
            {
                if (_model != null)
                    danglingReferences = ModelSanitizer.DetectDanglingPartitionReferences(_model);
            }
            catch (Exception diagnosticsEx)
            {
                if (_logger != null)
                    _ = _logger.LogWarningAsync($"Dangling-reference diagnostics failed: {diagnosticsEx.Message}");
            }

            if (_externalTransactionActive)
            {
                // Inside an explicit server transaction, the usual Database.Refresh() recovery below is
                // actively harmful: refreshing the AMO database while the transaction is open desyncs
                // its version tracking, and every subsequent SaveChanges in that transaction then fails
                // with "The base version must not be negative when impact is requested for a
                // transaction" — regardless of what the write was (observed live across hierarchy,
                // named-expression, and table writes; MCP_LIVE_MODEL_AUDIT.md, 2026-07-06 findings).
                // Instead, mark the transaction as poisoned: further writes are blocked with a clear
                // error and the caller must roll the transaction back (which discards the dirty
                // in-memory state along with everything else).
                _externalTransactionPoisoned = true;
                if (_logger != null)
                    _ = _logger.LogWarningAsync("SaveChanges failed inside an active transaction — transaction marked poisoned; rollback required.");
            }
            else
            {
                // CRITICAL: Discard dirty model state after a failed save.
                // When SaveChanges() throws, any objects added to the in-memory model (measures, tables, etc.)
                // remain as pending changes. Subsequent operations would include those stale objects in their
                // own SaveChanges() call, causing cascading failures with misleading error messages -
                // observed live as measure_delete failing with "The 'Shots' measure cannot be created because
                // a column with the same name already exists", naming an object the caller never touched.
                //
                // UndoLocalChanges() drops the pending edits from the model object we still hold;
                // Database.Refresh() then re-reads server state into the AMO cache. Both are needed:
                // Refresh() alone has been observed to leave the edits attached (they resurface on the next
                // save), and Undo alone leaves the AMO cache stale.
                try
                {
                    _model?.UndoLocalChanges();
                }
                catch (Exception undoEx)
                {
                    if (_logger != null)
                        _ = _logger.LogWarningAsync($"UndoLocalChanges after SaveChanges error failed: {undoEx.Message}");
                }

                try
                {
                    var server = _connectionManager.GetServer();
                    if (server?.Connected == true && server.Databases.Count > 0)
                    {
                        server.Databases[0].Refresh();
                    }
                }
                catch (Exception refreshEx)
                {
                    if (_logger != null)
                        _ = _logger.LogWarningAsync(
                            $"Failed to refresh model after SaveChanges error; dropping the connection so the " +
                            $"next operation reconnects from scratch: {refreshEx.Message}");

                    // The AMO cache may still hold the dirty edits, and a cached server would hand them
                    // straight back on the next EnsureConnected(). Force a full reconnect instead of
                    // letting the poisoned state survive.
                    try
                    {
                        _connectionManager.Disconnect();
                    }
                    catch (Exception disconnectEx)
                    {
                        if (_logger != null)
                            _ = _logger.LogWarningAsync($"Disconnect after failed refresh failed: {disconnectEx.Message}");
                    }
                }
                _model = null; // Force re-fetch on next EnsureConnected()
            }
            
            // Record failure in health state (classifier will determine state transition)
            if (_healthStateService != null)
                {
                await _healthStateService.RecordOperationFailureAsync(
                    "SaveChanges",
                    ex,
                    expression: null,
                    cancellationToken);
            }
            
            // Check if session was invalidated (model reloaded or desktop disconnected)
            // This is handled by SaveChangesPolicy error classification, but we check here too
            var stackTrace = ex.StackTrace ?? "";
            if (stackTrace.Contains("MODEL_RELOADED", StringComparison.OrdinalIgnoreCase) ||
                stackTrace.Contains("DESKTOP_DISCONNECTED", StringComparison.OrdinalIgnoreCase))
                    {
                        _sessionGuard.InvalidateSession();
                    }
                    
            // Throw exception (NO RETRY)
            var failureMessage = BuildSaveChangesErrorMessage(ex, danglingReferences);
            if (_externalTransactionPoisoned)
            {
                failureMessage += " NOTE: this failure occurred inside an active transaction, which is now " +
                    "unusable — call transaction_rollback before attempting further writes.";
            }
            throw new InvalidOperationException(failureMessage, ex);
        }
        
        // Check for restart detection (session fingerprint changes)
        if (_healthStateService != null)
        {
            var currentDatabase = _connectionManager.GetServer().Databases[0];
            var restartDetected = _healthStateService.CheckRestartDetected(
                currentPort: _connectionManager.ConnectionString,
                currentDatabaseId: currentDatabase.ID,
                currentModelLastModified: null); // TODO: Get last modified timestamp if available
            
            if (restartDetected && _logger != null)
            {
                await _logger.LogInfoAsync("Desktop restart detected - model health reset to CLEAN", cancellationToken);
            }
        }
    }
    
    public void RefreshModel()
    {
        // Force refresh by clearing the cached model
        // Next call to GetModel() or EnsureConnected() will get a fresh reference
        _model = null;
        
        if (_logger != null)
            _ = _logger.LogInfoAsync("Model cache cleared, will refresh on next access");
    }

    internal static string BuildSaveChangesErrorMessage(Exception ex, IReadOnlyList<string>? danglingReferences = null)
    {
        var message = ex.Message ?? string.Empty;

        if (!message.Contains("'4096' locale is not supported", StringComparison.OrdinalIgnoreCase))
            return $"SaveChanges failed: {message}";

        // On a custom-locale model the engine prefixes essentially every validation failure with the 4096
        // complaint, so the clause *after* it is what actually identifies the problem. Keep the raw engine
        // message: the secondary cause varies (dangling object, unresolved query, name collision) and it is
        // the only thing that distinguishes them.
        var parts = new List<string>
        {
            "Model save failed: the model culture is an unsupported custom locale (LCID 4096), " +
            "which makes the engine reject every save on this model."
        };

        if (message.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
        {
            var objectType = message.Contains("Relationship object", StringComparison.OrdinalIgnoreCase)
                ? "a dangling relationship reference"
                : message.Contains("Partition object", StringComparison.OrdinalIgnoreCase)
                    ? "a dangling partition reference (data refresh failed)"
                    : "a dangling object reference";
            parts.Add($"The model metadata also contains {objectType}.");
        }

        if (danglingReferences is { Count: > 0 })
        {
            parts.Add(
                "Unresolved Power Query references detected: " +
                string.Join("; ", danglingReferences.Take(5)) +
                ". These partitions are already broken in the .pbix - repair or delete those tables in " +
                "Power BI Desktop.");
        }

        parts.Add(
            "Automatic culture repair ran before this save and did not resolve it; set a valid model culture " +
            "in File → Options → Regional Settings, then retry.");
        parts.Add($"Engine error: {message}");

        return string.Join(" ", parts);
    }
    
    public Microsoft.AnalysisServices.Tabular.Server GetServer()
    {
        return _connectionManager.GetServer();
    }
    
    /// <summary>
    /// Verifies that we're still connected to the expected model
    /// If a mismatch is detected, updates the tracked model to match the current connection
    /// (This handles the case where connect_model was called to reconnect to a different model)
    /// </summary>
    public void VerifyConnectedModel()
    {
        // If no model is tracked yet, no verification needed (first connection)
        if (_connectedDatabaseName == null)
            return;
        
        // Ensure we have a connection and model loaded first
        EnsureConnected();
        
        var server = _connectionManager.GetServer();
        if (!server.Connected)
            throw new InvalidOperationException("Server is not connected");
        
        var currentDatabase = server.Databases[0];
        
        // Verify we're still connected to the same model
        if (currentDatabase.Name != _connectedDatabaseName || 
            currentDatabase.ID != _connectedDatabaseId)
        {
            // Model mismatch detected - update tracked model to match current connection
            // This handles the case where connect_model was called to reconnect to a different model
            var oldModelId = _connectedDatabaseId;
            var oldModelName = _connectedDatabaseName;
            
            _connectedDatabaseName = currentDatabase.Name;
            _connectedDatabaseId = currentDatabase.ID;
            _model = currentDatabase.Model; // Update model reference to match current connection
            
            if (_logger != null)
            {
                _ = _logger.LogInfoAsync(
                    $"Model mismatch detected and updated: " +
                    $"Previous model '{oldModelName}' (ID: {oldModelId}) -> " +
                    $"Current model '{currentDatabase.Name}' (ID: {currentDatabase.ID}). " +
                    "This typically occurs after calling 'connect_model' to reconnect to a different model.");
            }
        }
    }
    
    public async Task WaitForIdleAsync(CancellationToken cancellationToken = default)
    {
        // Note: IdleModelFence removed - replaced with robustness kernel
        // WaitForIdleAsync is no longer needed as SingleWriterGate handles concurrency
        await Task.CompletedTask;
    }
}




