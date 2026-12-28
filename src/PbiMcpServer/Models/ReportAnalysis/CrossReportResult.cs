using System.Collections.Generic;

namespace PbiMcpServer.Models.ReportAnalysis;

public class CrossReportResult
{
    public string Item { get; set; } = string.Empty;
    public string ItemType { get; set; } = string.Empty;
    public List<CrossReportUsage> DirectUsageByReport { get; set; } = new();
    public CrossReportSummary Summary { get; set; } = new();
    public string Note { get; set; } = string.Empty;
}

public class CrossReportUsage
{
    public string Report { get; set; } = string.Empty;
    public string ReportId { get; set; } = string.Empty;
    public bool Used { get; set; }
    public int? Visuals { get; set; }
}

public class CrossReportSummary
{
    public int TotalReports { get; set; }
    public int ReportsDirectlyUsing { get; set; }
    public int ReportsNotDirectlyUsing { get; set; }
}

