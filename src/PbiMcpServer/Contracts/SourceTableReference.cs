namespace PbiMcpServer.Contracts;

public class SourceTableReference
{
    public string Name { get; set; } = string.Empty;
    public string? Schema { get; set; }
    public string? Catalog { get; set; }
    public string? SourceType { get; set; }
    public string? FullyQualifiedName { get; set; }
    public List<string> ReferencedBy { get; set; } = new();

    public string ParseStatus { get; set; } = "success";
    public double ParseConfidence { get; set; } = 1.0;
    public string? MExpressionSnippet { get; set; }
    public List<string> ParseWarnings { get; set; } = new();

    public List<SourceComponent>? Sources { get; set; }
    public Dictionary<string, string>? ColumnMappings { get; set; }
}

public class SourceComponent
{
    public string Name { get; set; } = string.Empty;
    public string? Schema { get; set; }
    public string Role { get; set; } = "primary";
}

public class CalculatedTableInfo
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = "calculated";
    public string? DaxExpression { get; set; }
}
