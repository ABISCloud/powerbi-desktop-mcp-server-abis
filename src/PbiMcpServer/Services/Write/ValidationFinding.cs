namespace PbiMcpServer.Services.Write;

public sealed class ValidationFinding
{
    public string Rule { get; init; } = string.Empty;
    public string Severity { get; init; } = "error";
    public string? Location { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? Suggestion { get; init; }
}
