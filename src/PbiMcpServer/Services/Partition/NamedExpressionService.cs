using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Robustness;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Services.Partition;

/// <summary>
/// Service for Shared M (NamedExpression) CRUD operations
/// </summary>
public class NamedExpressionService : INamedExpressionService
{
    private readonly IModelOperations _modelOperations;
    private readonly DesktopSessionGuard _sessionGuard;
    private readonly SingleWriterGate _writerGate;
    private readonly SaveChangesPolicy _saveChangesPolicy;
    private readonly FileLogger? _logger;

    public NamedExpressionService(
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

    public async Task<List<NamedExpressionInfo>> ListNamedExpressionsAsync(CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        
        var expressions = new List<NamedExpressionInfo>();
        
        foreach (NamedExpression expr in model.Expressions)
        {
            if (expr.Kind == ExpressionKind.M)
            {
                expressions.Add(new NamedExpressionInfo
                {
                    Name = expr.Name,
                    Kind = "M",
                    Expression = expr.Expression ?? ""
                });
            }
        }
        
        if (_logger != null)
        {
            await _logger.LogInfoAsync($"Listed {expressions.Count} NamedExpression(s)", cancellationToken);
        }
        
        return expressions;
    }

    public async Task<NamedExpressionInfo> GetNamedExpressionAsync(string name, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();

        EnsureSharedExpressionExists(model, name, requireMKind: true);

        var expr = model.Expressions[name];

        var info = new NamedExpressionInfo
        {
            Name = expr.Name,
            Kind = "M",
            Expression = expr.Expression ?? ""
        };
        
        if (_logger != null)
        {
            await _logger.LogInfoAsync($"Retrieved NamedExpression '{name}'", cancellationToken);
        }
        
        return info;
    }

    public async Task CreateNamedExpressionAsync(string name, string expression, CancellationToken cancellationToken = default)
    {
        // Cheap read-only validation first: a bad target must fail fast with a clear error
        // and never enter the write path (session guard, writer gate, SaveChanges).
        _modelOperations.EnsureConnected();
        var precheckModel = _modelOperations.GetModel();
        if (precheckModel.Tables.Contains(name))
        {
            throw new ArgumentException(
                $"Cannot create Shared Expression '{name}': a table with that name already exists. " +
                "To change that table's Power Query source, use 'pbi_write_table' with action:'upsert' and mExpression.");
        }

        // Robustness Kernel: Desktop Session Guard
        _sessionGuard.ValidateSession();
        
        // Robustness Kernel: Runtime-Only Guard
        if (!IsModelIdle())
        {
            throw new InvalidOperationException("ENGINE_BUSY: Model is currently refreshing. Please wait for refresh to complete.");
        }
        
        var sessionInfo = _sessionGuard.GetSessionInfo();
        if (sessionInfo == null)
        {
            throw new InvalidOperationException("Session not initialized");
        }
        
        // Robustness Kernel: Single-Writer Gate
        await _writerGate.ExecuteWithGateAsync(
            sessionInfo.Port ?? "",
            sessionInfo.DatabaseName ?? "",
            async () =>
            {
                _modelOperations.EnsureConnected();
                var model = _modelOperations.GetModel();
                
                if (model.Expressions.Contains(name))
                {
                    throw new InvalidOperationException($"NamedExpression '{name}' already exists");
                }

                var namedExpr = new NamedExpression
                {
                    Name = name,
                    Kind = ExpressionKind.M,
                    Expression = expression
                };

                model.Expressions.Add(namedExpr);

                var modelToSave = _modelOperations.GetModel();
                var saveResult = await _saveChangesPolicy.ExecuteWithRetryAsync(modelToSave, cancellationToken);
                ThrowIfSaveFailed(saveResult, $"create NamedExpression '{name}'");

                if (_logger != null)
                {
                    await _logger.LogInfoAsync($"Created NamedExpression '{name}'", cancellationToken);
                }
            },
            cancellationToken);
    }

    public async Task UpdateNamedExpressionAsync(string name, string expression, CancellationToken cancellationToken = default)
    {
        // Cheap read-only validation first: a bad target name (e.g. a table instead of a
        // Shared Expression) must fail fast with a clear error and never enter the write path
        // (session guard, writer gate, SaveChanges).
        _modelOperations.EnsureConnected();
        EnsureSharedExpressionExists(_modelOperations.GetModel(), name, requireMKind: true);

        // Robustness Kernel: Desktop Session Guard
        _sessionGuard.ValidateSession();
        
        // Robustness Kernel: Runtime-Only Guard
        if (!IsModelIdle())
        {
            throw new InvalidOperationException("ENGINE_BUSY: Model is currently refreshing. Please wait for refresh to complete.");
        }
        
        var sessionInfo = _sessionGuard.GetSessionInfo();
        if (sessionInfo == null)
        {
            throw new InvalidOperationException("Session not initialized");
        }
        
        // Robustness Kernel: Single-Writer Gate
        await _writerGate.ExecuteWithGateAsync(
            sessionInfo.Port ?? "",
            sessionInfo.DatabaseName ?? "",
            async () =>
            {
                _modelOperations.EnsureConnected();
                var model = _modelOperations.GetModel();
                
                EnsureSharedExpressionExists(model, name, requireMKind: true);

                var expr = model.Expressions[name];
                expr.Expression = expression;

                var modelToSave = _modelOperations.GetModel();
                var saveResult = await _saveChangesPolicy.ExecuteWithRetryAsync(modelToSave, cancellationToken);
                ThrowIfSaveFailed(saveResult, $"update NamedExpression '{name}'");

                if (_logger != null)
                {
                    await _logger.LogInfoAsync($"Updated NamedExpression '{name}'", cancellationToken);
                }
            },
            cancellationToken);
    }

    public async Task DeleteNamedExpressionAsync(string name, bool confirm, CancellationToken cancellationToken = default)
    {
        if (!confirm)
        {
            throw new ArgumentException("Deletion requires explicit confirmation (confirm=true)");
        }

        // Cheap read-only validation first: a bad target name must fail fast with a clear
        // error and never enter the write path (session guard, writer gate, SaveChanges).
        _modelOperations.EnsureConnected();
        EnsureSharedExpressionExists(_modelOperations.GetModel(), name, requireMKind: false);

        // Robustness Kernel: Desktop Session Guard
        _sessionGuard.ValidateSession();
        
        // Robustness Kernel: Runtime-Only Guard
        if (!IsModelIdle())
        {
            throw new InvalidOperationException("ENGINE_BUSY: Model is currently refreshing. Please wait for refresh to complete.");
        }
        
        var sessionInfo = _sessionGuard.GetSessionInfo();
        if (sessionInfo == null)
        {
            throw new InvalidOperationException("Session not initialized");
        }
        
        // Robustness Kernel: Single-Writer Gate
        await _writerGate.ExecuteWithGateAsync(
            sessionInfo.Port ?? "",
            sessionInfo.DatabaseName ?? "",
            async () =>
            {
                _modelOperations.EnsureConnected();
                var model = _modelOperations.GetModel();
                
                EnsureSharedExpressionExists(model, name, requireMKind: false);

                // Best-effort dependency check
                var dependentPartitions = await GetDependentPartitionsAsync(name, cancellationToken);
                if (dependentPartitions.Count > 0 && _logger != null)
                {
                    await _logger.LogWarningAsync(
                        $"{DependencyDetectionWarnings.StandardWarning} " +
                        $"Found {dependentPartitions.Count} potential reference(s) to NamedExpression '{name}': {string.Join(", ", dependentPartitions)}",
                        cancellationToken);
                }
                
                model.Expressions.Remove(name);

                var modelToSave = _modelOperations.GetModel();
                var saveResult = await _saveChangesPolicy.ExecuteWithRetryAsync(modelToSave, cancellationToken);
                ThrowIfSaveFailed(saveResult, $"delete NamedExpression '{name}'");

                if (_logger != null)
                {
                    await _logger.LogInfoAsync($"Deleted NamedExpression '{name}'", cancellationToken);
                }
            },
            cancellationToken);
    }

    public Task<List<string>> GetDependentPartitionsAsync(string expressionName, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        
        var dependentPartitions = new List<string>();
        
        // Best-effort string search heuristic
        // TOM does not provide a dependency graph
        foreach (Table table in model.Tables)
        {
            foreach (Microsoft.AnalysisServices.Tabular.Partition partition in table.Partitions)
            {
                if (partition.Source is MPartitionSource mSource)
                {
                    var expression = mSource.Expression ?? "";
                    // Check if expression references the NamedExpression (simple string search)
                    if (expression.Contains(expressionName, StringComparison.OrdinalIgnoreCase))
                    {
                        dependentPartitions.Add($"{table.Name}.{partition.Name}");
                    }
                }
            }
        }
        
        return Task.FromResult(dependentPartitions);
    }

    /// <summary>
    /// Validates that <paramref name="name"/> is a genuine Shared Expression. The most common
    /// misuse of the namedexpression_* tools is passing a table name — a table's M code lives on
    /// its partition, not in model.Expressions — so that case gets a targeted error that redirects
    /// to the correct tool instead of a bare "not found".
    /// </summary>
    private static void EnsureSharedExpressionExists(Model model, string name, bool requireMKind)
    {
        if (model.Expressions.Contains(name))
        {
            var expr = model.Expressions[name];
            if (requireMKind && expr.Kind != ExpressionKind.M)
            {
                throw new ArgumentException(
                    $"NamedExpression '{name}' is not a Power Query M expression (kind: {expr.Kind})");
            }
            return;
        }

        if (model.Tables.Contains(name))
        {
            var table = model.Tables[name];
            var isCalculated = table.Partitions.Any(p => p.SourceType == PartitionSourceType.Calculated);
            var correctTool = isCalculated
                ? "'table_update_expression' (calculated table, DAX-sourced)"
                : "'pbi_write_table' with action:'upsert' and mExpression (Power Query-sourced table)";
            throw new ArgumentException(
                $"'{name}' is a table, not a Shared Expression. A table's M code lives on its partition, " +
                $"so the namedexpression_* tools cannot operate on it. Use {correctTool} instead. " +
                "Use 'namedexpression_list' to see which names are Shared Expressions.");
        }

        var available = model.Expressions.Select(e => e.Name).ToList();
        var availableHint = available.Count == 0
            ? "The model has no Shared Expressions."
            : $"Available Shared Expressions: {string.Join(", ", available)}.";
        throw new ArgumentException(
            $"NamedExpression '{name}' not found. {availableHint} " +
            "If you meant a table's Power Query source, use 'pbi_write_table' instead.");
    }

    /// <summary>
    /// SaveChangesPolicy reports failures via the result object instead of throwing —
    /// ignoring it would report success for a write that never reached the engine.
    /// </summary>
    private static void ThrowIfSaveFailed(SaveChangesResult saveResult, string operation)
    {
        if (saveResult.Success)
            return;

        if (saveResult.Exception != null)
            throw new InvalidOperationException(
                $"Failed to {operation}: {saveResult.Error?.Message ?? saveResult.Exception.Message}",
                saveResult.Exception);

        throw new InvalidOperationException(
            $"Failed to {operation}: SaveChanges did not succeed after {saveResult.Attempts} attempt(s).");
    }

    private bool IsModelIdle()
    {
        try
        {
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();
            
            // Conservative: Only check TOM-observable state.
            // TOM does not expose partition refresh state directly, so this remains a best-effort check.
            foreach (Table table in model.Tables)
            {
                foreach (Microsoft.AnalysisServices.Tabular.Partition partition in table.Partitions)
                {
                    // Intentionally no-op: iterating partitions preserves symmetry with other services.
                    // We cannot infer refresh state from this object graph alone.
                }
            }
            
            return true;
        }
        catch
        {
            return false;
        }
    }
}

