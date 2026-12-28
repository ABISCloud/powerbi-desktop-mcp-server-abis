using System;
using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Tracks token usage during document generation
/// </summary>
public class TokenUsageTracker
{
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public int TotalTokens => InputTokens + OutputTokens;
    
    /// <summary>
    /// Token usage by phase.
    /// </summary>
    public Dictionary<string, PhaseTokenUsage> PhaseUsage { get; set; } = new();
    
    /// <summary>
    /// Token usage by slice (data sources).
    /// </summary>
    public Dictionary<string, SliceTokenUsage> SliceInputs { get; set; } = new();
    
    /// <summary>
    /// Execution log lines captured during accumulation.
    /// </summary>
    public List<string> ExecutionLog { get; set; } = new();
    
    /// <summary>
    /// Workflow timestamps and counters.
    /// </summary>
    public DateTime WorkflowStartedAt { get; set; }
    public DateTime WorkflowCompletedAt { get; set; }
    public int TotalPhasesExecuted { get; set; }
    public int SlicesRetrieved { get; set; }
    
    /// <summary>
    /// Estimates token usage based on content length if actual tokens not available.
    /// </summary>
    public static TokenUsageTracker EstimateFromContent(int inputCharacterCount, int outputCharacterCount)
    {
        // Formula: EstimatedTokens = (CharacterCount / 4) * 1.15
        const double charsPerToken = 4.0;
        const double overhead = 1.15;
        
        var inputTokens = (int)Math.Ceiling((inputCharacterCount / charsPerToken) * overhead);
        var outputTokens = (int)Math.Ceiling((outputCharacterCount / charsPerToken) * overhead);
        
        return new TokenUsageTracker
        {
            InputTokens = inputTokens,
            OutputTokens = outputTokens
        };
    }
}

/// <summary>
/// Token usage for a specific phase
/// </summary>
public class PhaseTokenUsage
{
    public string PhaseName { get; set; } = string.Empty;
    public int PhaseNumber { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public int TotalTokens => InputTokens + OutputTokens;
}

/// <summary>
/// Token usage for a specific slice (data source).
/// </summary>
public class SliceTokenUsage
{
    public string SliceName { get; set; } = string.Empty;
    public int CharacterCount { get; set; }
    public int EstimatedTokens { get; set; }
    public DateTime RetrievedAt { get; set; }
}
