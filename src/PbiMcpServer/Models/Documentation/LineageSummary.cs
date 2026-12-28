using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation;

public class LineageSummary
{
    public int ColumnCount { get; set; }
    public int MeasureCount { get; set; }
    public int TableCount { get; set; }
    public int RelationshipCount { get; set; }
    public IReadOnlyList<string> TopTables { get; set; } = new List<string>();
    public IReadOnlyList<string> TopMeasures { get; set; } = new List<string>();
}







