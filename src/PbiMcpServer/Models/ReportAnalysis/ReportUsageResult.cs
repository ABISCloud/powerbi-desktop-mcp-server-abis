using System.Collections.Generic;

namespace PbiMcpServer.Models.ReportAnalysis;

public class ReportUsageResult
{
    public string Report { get; set; } = "current";
    public string ReportId { get; set; } = string.Empty;
    public DirectUsage DirectUsage { get; set; } = new();
    public UsageSummary Summary { get; set; } = new();
    public int Pages { get; set; }
    public int Visuals { get; set; }
    public string Note { get; set; } = string.Empty;
}

public class DirectUsage
{
    public List<ColumnUsage> Columns { get; set; } = new();
    public List<MeasureUsage> Measures { get; set; } = new();
    public List<string> Tables { get; set; } = new();
}

public class UsageSummary
{
    public int ColumnsCount { get; set; }
    public int MeasuresCount { get; set; }
    public int TablesCount { get; set; }
}

public class ColumnUsage
{
    public string Table { get; set; } = string.Empty;
    public string Column { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public int? VisualsUsing { get; set; }
}

public class MeasureUsage
{
    public string Name { get; set; } = string.Empty;
    public string Table { get; set; } = string.Empty;
    public int? VisualsUsing { get; set; }
}

