using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Accumulates token usage across autodoc phases, slices, and outputs.
/// </summary>
public class TokenAccumulationService
{
    private const double CharsPerToken = 4.0;
    private const double Overhead = 1.15;

    private readonly object _lock = new();
    private readonly ILogger<TokenAccumulationService>? _logger;
    private readonly HashSet<string> _completedPhases = new(StringComparer.OrdinalIgnoreCase);
    private TokenUsageTracker _tracker = new();

    public TokenAccumulationService(ILogger<TokenAccumulationService>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Record retrieval of a slice (input only). Optionally attributes tokens to a phase.
    /// </summary>
    public void RecordSlice(string sliceName, int characterCount, string? phaseName = null, int? phaseNumber = null)
    {
        if (string.IsNullOrWhiteSpace(sliceName))
        {
            throw new ArgumentNullException(nameof(sliceName), "Slice name is required for token tracking.");
        }

        var tokens = EstimateTokens(characterCount);

        lock (_lock)
        {
            EnsureWorkflowStarted();

            if (!_tracker.SliceInputs.TryGetValue(sliceName, out var sliceUsage))
            {
                sliceUsage = new SliceTokenUsage
                {
                    SliceName = sliceName,
                    RetrievedAt = DateTime.UtcNow
                };
                _tracker.SliceInputs[sliceName] = sliceUsage;
            }

            sliceUsage.CharacterCount += Math.Max(0, characterCount);
            sliceUsage.EstimatedTokens += tokens;

            _tracker.InputTokens += tokens;
            _tracker.SlicesRetrieved += 1;

            if (!string.IsNullOrWhiteSpace(phaseName))
            {
                var phase = EnsurePhase(phaseName, phaseNumber);
                phase.InputTokens += tokens;
            }

            AppendLog($"Slice '{sliceName}' retrieved: {characterCount:N0} chars -> {tokens:N0} tokens (input)");
            _logger?.LogInformation("Slice '{Slice}' recorded: {Chars:N0} chars -> {Tokens:N0} tokens", sliceName, characterCount, tokens);
        }
    }

    /// <summary>
    /// Record input associated with a phase.
    /// </summary>
    public void RecordPhaseInput(string phaseName, int phaseNumber, int characterCount)
    {
        var tokens = EstimateTokens(characterCount);

        lock (_lock)
        {
            EnsureWorkflowStarted();
            var phase = EnsurePhase(phaseName, phaseNumber);
            phase.InputTokens += tokens;
            _tracker.InputTokens += tokens;
            AppendLog($"Phase {phaseNumber} '{phaseName}' input: {characterCount:N0} chars -> {tokens:N0} tokens");
        }
    }

    /// <summary>
    /// Record output associated with a phase (e.g., generated markdown).
    /// </summary>
    public void RecordPhaseOutput(string phaseName, int phaseNumber, int characterCount)
    {
        var tokens = EstimateTokens(characterCount);

        lock (_lock)
        {
            EnsureWorkflowStarted();
            var phase = EnsurePhase(phaseName, phaseNumber);
            phase.OutputTokens += tokens;
            _tracker.OutputTokens += tokens;
            AppendLog($"Phase {phaseNumber} '{phaseName}' output: {characterCount:N0} chars -> {tokens:N0} tokens");
        }
    }

    /// <summary>
    /// Mark a phase as complete (increments phase counter once).
    /// </summary>
    public void RecordPhaseComplete(string phaseName, int phaseNumber)
    {
        lock (_lock)
        {
            EnsureWorkflowStarted();
            if (_completedPhases.Add(phaseName))
            {
                _tracker.TotalPhasesExecuted += 1;
                AppendLog($"Phase {phaseNumber} '{phaseName}' completed");
            }
        }
    }

    /// <summary>
    /// Mark workflow completion.
    /// </summary>
    public void RecordWorkflowComplete()
    {
        lock (_lock)
        {
            if (_tracker.WorkflowCompletedAt == default)
            {
                _tracker.WorkflowCompletedAt = DateTime.UtcNow;
                AppendLog("Workflow completed");
            }
        }
    }

    /// <summary>
    /// Adds a free-form execution log entry.
    /// </summary>
    public void AppendLog(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        lock (_lock)
        {
            _tracker.ExecutionLog.Add($"[{DateTime.UtcNow:HH:mm:ss}] {message}");
        }
    }

    /// <summary>
    /// Returns a snapshot of accumulated usage.
    /// </summary>
    public TokenUsageTracker GetAccumulatedUsage()
    {
        lock (_lock)
        {
            if (_tracker.WorkflowCompletedAt == default)
            {
                _tracker.WorkflowCompletedAt = DateTime.UtcNow;
            }

            return new TokenUsageTracker
            {
                InputTokens = _tracker.InputTokens,
                OutputTokens = _tracker.OutputTokens,
                PhaseUsage = _tracker.PhaseUsage.ToDictionary(
                    kvp => kvp.Key,
                    kvp => new PhaseTokenUsage
                    {
                        PhaseName = kvp.Value.PhaseName,
                        PhaseNumber = kvp.Value.PhaseNumber,
                        InputTokens = kvp.Value.InputTokens,
                        OutputTokens = kvp.Value.OutputTokens
                    },
                    StringComparer.OrdinalIgnoreCase),
                SliceInputs = _tracker.SliceInputs.ToDictionary(
                    kvp => kvp.Key,
                    kvp => new SliceTokenUsage
                    {
                        SliceName = kvp.Value.SliceName,
                        CharacterCount = kvp.Value.CharacterCount,
                        EstimatedTokens = kvp.Value.EstimatedTokens,
                        RetrievedAt = kvp.Value.RetrievedAt
                    },
                    StringComparer.OrdinalIgnoreCase),
                ExecutionLog = new List<string>(_tracker.ExecutionLog),
                WorkflowStartedAt = _tracker.WorkflowStartedAt,
                WorkflowCompletedAt = _tracker.WorkflowCompletedAt,
                TotalPhasesExecuted = _tracker.TotalPhasesExecuted,
                SlicesRetrieved = _tracker.SlicesRetrieved
            };
        }
    }

    private static int EstimateTokens(int characterCount)
    {
        var normalized = Math.Max(0, characterCount);
        return (int)Math.Ceiling((normalized / CharsPerToken) * Overhead);
    }

    private PhaseTokenUsage EnsurePhase(string phaseName, int? phaseNumber)
    {
        if (string.IsNullOrWhiteSpace(phaseName))
        {
            throw new ArgumentNullException(nameof(phaseName), "Phase name is required for token tracking.");
        }

        if (!_tracker.PhaseUsage.TryGetValue(phaseName, out var phase))
        {
            phase = new PhaseTokenUsage
            {
                PhaseName = phaseName,
                PhaseNumber = phaseNumber ?? 0
            };
            _tracker.PhaseUsage[phaseName] = phase;
        }
        else if (phaseNumber.HasValue)
        {
            phase.PhaseNumber = phaseNumber.Value;
        }

        return phase;
    }

    private void EnsureWorkflowStarted()
    {
        if (_tracker.WorkflowStartedAt == default)
        {
            _tracker.WorkflowStartedAt = DateTime.UtcNow;
            AppendLog("Workflow started");
        }
    }
}

