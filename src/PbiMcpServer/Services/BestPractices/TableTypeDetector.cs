using System.Text.RegularExpressions;
using PbiMcpServer.Models.BestPractices;

namespace PbiMcpServer.Services.BestPractices;

public interface ITableTypeDetector
{
    TableTypeDetectionResult Detect(string tableName, string? mCode);
}

/// <summary>
/// Detects table type (dimension, fact, staging, bridge) using naming and M code heuristics.
/// </summary>
public class TableTypeDetector : ITableTypeDetector
{
    private static readonly Regex DimensionNamePattern = new(@"(?i)\b(dim|dimension)\b|^dim[_\-]|[_\-]dim\b|^dimension[_\-]", RegexOptions.Compiled);
    private static readonly Regex FactNamePattern = new(@"(?i)\b(fact|fct)\b|^fact[_\-]|[_\-]fact\b|^fct[_\-]", RegexOptions.Compiled);
    private static readonly Regex StagingNamePattern = new(@"(?i)\b(prep|stg|raw|staging|bronze)\b|^prep[_\-]|^stg[_\-]|^raw[_\-]", RegexOptions.Compiled);
    private static readonly Regex BridgeNamePattern = new(@"(?i)\b(bridge|link)\b|^bridge[_\-]|[_\-]bridge\b", RegexOptions.Compiled);

    public TableTypeDetectionResult Detect(string tableName, string? mCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);

        var scores = new Dictionary<TableType, int>
        {
            [TableType.Dimension] = 0,
            [TableType.Fact] = 0,
            [TableType.Staging] = 0,
            [TableType.Bridge] = 0
        };
        var reasons = new List<string>();

        AddNameScores(tableName, scores, reasons);
        AddMCodeScores(mCode, scores, reasons);

        var best = scores.OrderByDescending(kvp => kvp.Value).First();
        var resultType = best.Value > 0 ? best.Key : TableType.Unknown;

        return new TableTypeDetectionResult
        {
            TableType = resultType,
            Scores = scores,
            Reasons = reasons
        };
    }

    private static void AddNameScores(string tableName, IDictionary<TableType, int> scores, ICollection<string> reasons)
    {
        if (DimensionNamePattern.IsMatch(tableName))
        {
            scores[TableType.Dimension] += 3;
            reasons.Add("Name pattern suggests dimension (DIM/Dimension).");
        }

        if (FactNamePattern.IsMatch(tableName))
        {
            scores[TableType.Fact] += 3;
            reasons.Add("Name pattern suggests fact (FACT/FCT).");
        }

        if (StagingNamePattern.IsMatch(tableName))
        {
            scores[TableType.Staging] += 3;
            reasons.Add("Name pattern suggests staging/prep/raw.");
        }

        if (BridgeNamePattern.IsMatch(tableName))
        {
            scores[TableType.Bridge] += 3;
            reasons.Add("Name pattern suggests bridge/link.");
        }
    }

    private static void AddMCodeScores(string? mCode, IDictionary<TableType, int> scores, ICollection<string> reasons)
    {
        if (string.IsNullOrWhiteSpace(mCode))
        {
            return;
        }

        var code = mCode.ToLowerInvariant();

        if (code.Contains("table.distinct"))
        {
            scores[TableType.Dimension] += 2;
            reasons.Add("M code uses Table.Distinct (common for dimension deduplication).");
        }

        if (code.Contains("table.addindexcolumn"))
        {
            scores[TableType.Dimension] += 2;
            reasons.Add("M code uses Table.AddIndexColumn (surrogate key pattern).");
        }

        if (code.Contains("value.nativequery") || code.Contains("oledb.query") || code.Contains("odbc.query"))
        {
            scores[TableType.Staging] += 2;
            reasons.Add("M code uses native queries/connectors (staging/prep pattern).");
        }

        if (code.Contains("table.buffer"))
        {
            scores[TableType.Staging] += 1;
            reasons.Add("M code uses Table.Buffer (often staging performance pattern).");
        }

        if (code.Contains("table.join") || code.Contains("table.nestedjoin"))
        {
            scores[TableType.Bridge] += 1;
            reasons.Add("M code performs joins (could indicate bridge/staging).");
        }

        if (code.Contains("table.group"))
        {
            scores[TableType.Fact] += 1;
            reasons.Add("M code aggregates via Table.Group (fact-like aggregation).");
        }

        if (code.Contains("incrementalrefreshpolicy") || code.Contains("rangeend(") || code.Contains("rangestart("))
        {
            scores[TableType.Fact] += 2;
            reasons.Add("Incremental refresh pattern detected (fact-like).");
        }
    }
}
