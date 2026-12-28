using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Services.Transaction;

public class TransactionService
{
    private readonly IModelOperations _modelOperations;
    private string? _activeTransactionId;
    private DateTime? _startedAtUtc;

    public TransactionService(IModelOperations modelOperations)
    {
        _modelOperations = modelOperations;
    }

    public string Begin()
    {
        if (!string.IsNullOrWhiteSpace(_activeTransactionId))
            throw new InvalidOperationException("A transaction is already active");

        var server = _modelOperations.GetServer();
        server.BeginTransaction();
        _activeTransactionId = Guid.NewGuid().ToString("N");
        _startedAtUtc = DateTime.UtcNow;
        // Let the write layer know: while this transaction is open, a failed SaveChanges must poison
        // the transaction instead of running the Database.Refresh() recovery (which desyncs AMO's
        // version tracking inside an open transaction — see ModelOperationsService).
        _modelOperations.SetExternalTransactionActive(true);
        return _activeTransactionId;
    }

    public void Commit(string transactionId)
    {
        EnsureActive(transactionId);
        if (_modelOperations.ExternalTransactionPoisoned)
        {
            throw new InvalidOperationException(
                "Cannot commit: a write inside this transaction failed, leaving it unusable. " +
                "Call transaction_rollback instead, then retry the operations in a new transaction.");
        }
        var server = _modelOperations.GetServer();
        server.CommitTransaction();
        _activeTransactionId = null;
        _startedAtUtc = null;
        _modelOperations.SetExternalTransactionActive(false);
    }

    public void Rollback(string transactionId)
    {
        EnsureActive(transactionId);
        var server = _modelOperations.GetServer();
        server.RollbackTransaction();
        _activeTransactionId = null;
        _startedAtUtc = null;
        _modelOperations.SetExternalTransactionActive(false);

        // Discard any dirty in-memory TOM state left over from writes inside the rolled-back
        // transaction (including failed ones): refresh the client-side database from the server —
        // safe now that the transaction is closed — and drop the cached Model reference.
        try
        {
            if (server?.Connected == true && server.Databases.Count > 0)
            {
                server.Databases[0].Refresh();
            }
        }
        catch
        {
            // Best effort — the next EnsureConnected() re-fetches state anyway.
        }
        _modelOperations.RefreshModel();
    }

    public object Status(string? transactionId)
    {
        if (!string.IsNullOrWhiteSpace(transactionId) && !string.Equals(_activeTransactionId, transactionId, StringComparison.OrdinalIgnoreCase))
        {
            return new { active = false, transactionId, startedAtUtc = (DateTime?)null, poisoned = false };
        }

        var active = !string.IsNullOrWhiteSpace(_activeTransactionId);
        return new
        {
            active,
            transactionId = _activeTransactionId,
            startedAtUtc = _startedAtUtc,
            // True when a write inside this transaction failed: further writes are blocked and only
            // transaction_rollback can end it.
            poisoned = active && _modelOperations.ExternalTransactionPoisoned
        };
    }

    private void EnsureActive(string transactionId)
    {
        if (string.IsNullOrWhiteSpace(_activeTransactionId))
            throw new InvalidOperationException("No active transaction");
        if (!string.Equals(_activeTransactionId, transactionId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Transaction ID mismatch");
    }
}
