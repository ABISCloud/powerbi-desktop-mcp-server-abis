namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Result from a single analysis phase
/// </summary>
public class PhaseResult
{
    public bool Success { get; set; }
    public string PhaseName { get; set; } = string.Empty;
    public int PhaseNumber { get; set; }
    public object? Data { get; set; }
    public List<string> Warnings { get; } = new();
    public List<string> Errors { get; } = new();
    public TimeSpan Duration { get; set; }
}
