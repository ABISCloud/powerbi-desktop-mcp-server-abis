using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation;

public class UnusedSummary
{
    public int UnusedColumns { get; set; }
    public int UnusedTables { get; set; }
    public int UnusedMeasures { get; set; }
    public IReadOnlyList<string> ColumnSamples { get; set; } = new List<string>();
    public IReadOnlyList<string> TableSamples { get; set; } = new List<string>();
    public IReadOnlyList<string> MeasureSamples { get; set; } = new List<string>();
}







