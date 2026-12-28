using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Central interface for model write operations
/// Provides unified access to TOM for all write operations
/// </summary>
public interface IModelOperations
{
    /// <summary>
    /// Gets the current connected Model instance
    /// </summary>
    Model GetModel();
    
    /// <summary>
    /// Saves changes to the model
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Validates that a model is connected
    /// </summary>
    void EnsureConnected();
    
    /// <summary>
    /// Forces a refresh of the model reference to get the latest state from the server
    /// Use this after SaveChangesAsync to ensure the model reflects newly created objects
    /// </summary>
    void RefreshModel();
    
    /// <summary>
    /// Gets the Server instance for checking connection state and refresh status
    /// </summary>
    Microsoft.AnalysisServices.Tabular.Server GetServer();
    
    /// <summary>
    /// Waits for the model to reach idle state before performing operations.
    /// This ensures Power BI Desktop has finished:
    /// - QueryStalenessEvaluator evaluation
    /// - Mashup query remapping
    /// - Dependency graph recalculation
    /// - Model rehydration
    /// Use this BEFORE creating tables to prevent race conditions.
    /// </summary>
    Task WaitForIdleAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Informs the write layer that an explicit (transaction_begin-style) server transaction has
    /// started (true) or ended via commit/rollback (false). While active, a failed SaveChanges must
    /// NOT trigger the usual database-Refresh recovery — refreshing the AMO database inside an open
    /// server transaction desyncs its version tracking, and every later SaveChanges in that
    /// transaction then fails with "The base version must not be negative when impact is requested
    /// for a transaction" (observed live; MCP_LIVE_MODEL_AUDIT.md, 2026-07-06 findings). Ending the
    /// transaction clears the poisoned flag.
    /// </summary>
    void SetExternalTransactionActive(bool active);

    /// <summary>
    /// True when a write inside the currently active explicit transaction has failed, leaving the
    /// transaction unusable: subsequent writes are blocked with a clear error until the caller rolls
    /// the transaction back, and transaction_commit refuses to commit it.
    /// </summary>
    bool ExternalTransactionPoisoned { get; }
}






