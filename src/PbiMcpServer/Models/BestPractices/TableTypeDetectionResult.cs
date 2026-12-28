using System.Collections.Generic;

namespace PbiMcpServer.Models.BestPractices;

public class TableTypeDetectionResult
{
    public TableType TableType { get; set; } = TableType.Unknown;

    /// <summary>
    /// Scores by table type used during detection. Useful for debugging decisions.
    /// </summary>
    public Dictionary<TableType, int> Scores { get; set; } = new();

    public List<string> Reasons { get; set; } = new();
}
