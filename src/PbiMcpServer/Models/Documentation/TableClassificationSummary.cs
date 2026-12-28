using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation;

public class TableClassificationSummary
{
    public IReadOnlyDictionary<string, int> CountsByCategory { get; set; } = new Dictionary<string, int>();
    public IReadOnlyList<string> FactTables { get; set; } = new List<string>();
    public IReadOnlyList<string> DimensionTables { get; set; } = new List<string>();
    public IReadOnlyList<string> BridgeTables { get; set; } = new List<string>();
    public IReadOnlyList<string> DateTables { get; set; } = new List<string>();
}







