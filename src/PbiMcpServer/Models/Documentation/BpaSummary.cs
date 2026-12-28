namespace PbiMcpServer.Models.Documentation;

public class BpaSummary
{
    public int TablesAnalyzed { get; set; }
    public int IssuesFound { get; set; }
    public string Severity { get; set; } = "Info";
    public string Notes { get; set; } = string.Empty;
}







