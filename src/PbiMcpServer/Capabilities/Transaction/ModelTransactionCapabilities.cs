using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Transaction;

namespace PbiMcpServer.Capabilities.Transaction;

public class ModelTransactionBegin : IMcpCapability
{
    private readonly TransactionService _transactionService;
    public string Name => "model.transactionBegin";

    public ModelTransactionBegin(TransactionService transactionService, FileLogger? logger = null)
    {
        _transactionService = transactionService;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var transactionId = _transactionService.Begin();
        return Task.FromResult<object?>(new { success = true, transactionId });
    }
}

public class ModelTransactionCommit : IMcpCapability
{
    private readonly TransactionService _transactionService;
    public string Name => "model.transactionCommit";

    public ModelTransactionCommit(TransactionService transactionService, FileLogger? logger = null)
    {
        _transactionService = transactionService;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("transactionId", out var idElement))
            throw new ArgumentException("transactionId is required");
        var transactionId = idElement.GetString();
        if (string.IsNullOrWhiteSpace(transactionId))
            throw new ArgumentException("transactionId is required");
        _transactionService.Commit(transactionId);
        return Task.FromResult<object?>(new { success = true, transactionId });
    }
}

public class ModelTransactionRollback : IMcpCapability
{
    private readonly TransactionService _transactionService;
    public string Name => "model.transactionRollback";

    public ModelTransactionRollback(TransactionService transactionService, FileLogger? logger = null)
    {
        _transactionService = transactionService;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || !parameters.Value.TryGetProperty("transactionId", out var idElement))
            throw new ArgumentException("transactionId is required");
        var transactionId = idElement.GetString();
        if (string.IsNullOrWhiteSpace(transactionId))
            throw new ArgumentException("transactionId is required");
        _transactionService.Rollback(transactionId);
        return Task.FromResult<object?>(new { success = true, transactionId });
    }
}

public class ModelTransactionStatus : IMcpCapability
{
    private readonly TransactionService _transactionService;
    public string Name => "model.transactionStatus";

    public ModelTransactionStatus(TransactionService transactionService, FileLogger? logger = null)
    {
        _transactionService = transactionService;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var transactionId = parameters?.TryGetProperty("transactionId", out var idElement) == true
            ? idElement.GetString()
            : null;
        var status = _transactionService.Status(transactionId);
        return Task.FromResult<object?>(status);
    }
}
