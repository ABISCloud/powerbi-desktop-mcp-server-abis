using System.Collections.Generic;

namespace PbiMcpServer.Models.ReportAnalysis;

public class ReportComparisonResult
{
    public List<string> Reports { get; set; } = new();
    public UsageComparison Comparison { get; set; } = new();
    public OverlapSummary Overlap { get; set; } = new();
    public string Note { get; set; } = string.Empty;
}

public class UsageComparison
{
    public Dictionary<string, int> Columns { get; set; } = new();
    public Dictionary<string, int> Measures { get; set; } = new();
    public Dictionary<string, int> Tables { get; set; } = new();
}

public class OverlapSummary
{
    public int ColumnsInAll { get; set; }
    public Dictionary<string, int> ColumnsUniqueTo { get; set; } = new();
}

