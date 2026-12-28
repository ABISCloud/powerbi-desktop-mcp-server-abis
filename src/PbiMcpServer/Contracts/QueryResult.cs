namespace PbiMcpServer.Contracts;

/// <summary>
/// DAX query execution result
/// </summary>
public class QueryResult
{
    public List<string> Columns { get; set; } = new();
    public List<List<object?>> Rows { get; set; } = new();
    public QueryDiagnostics? Diagnostics { get; set; }
}

public class QueryDiagnostics
{
    public bool IsValid { get; set; }
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public TimeSpan? ExecutionTime { get; set; }
}

