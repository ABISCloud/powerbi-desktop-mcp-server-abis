using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PbiMcpServer.Services.Rules;

/// <summary>
/// Classifies table expressions by risk level
/// </summary>
public class TableRiskClassifier : ITableRiskClassifier
{
    public TableExpressionRisk ClassifyExpression(string expression, ModelMetadata? modelMetadata = null)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return TableExpressionRisk.Medium; // Unknown = medium risk
        
        var cleaned = RemoveComments(expression);
        var upper = cleaned.ToUpperInvariant();
        
        // HIGH RISK: M/Power Query expressions - not DAX, must use MAXAN
        if (Regex.IsMatch(expression.TrimStart(), @"^let\s", RegexOptions.IgnoreCase))
        {
            return TableExpressionRisk.High;
        }

        // HIGH RISK: DATATABLE, constant rows with explicit types
        if (Regex.IsMatch(
            cleaned, 
            @"\bDATATABLE\s*\(", 
            RegexOptions.IgnoreCase))
        {
            return TableExpressionRisk.High;
        }
        
        // LOW RISK: Contract-based functions with predictable schema, no unsafe type inference
        // CALENDAR/GENERATESERIES provide schema via function contract.
        // DISTINCT/VALUES/ALL return typed columns from existing model objects — TOM validates these
        // directly and they do not trigger TMTransaction::InferTypesForCalcPartition unsafely.
        if (upper.Contains("CALENDAR") ||
            upper.Contains("GENERATESERIES") ||
            upper.Contains("DISTINCT") ||
            upper.Contains("VALUES") ||
            upper.Contains("ALL(") ||
            upper.Contains("ROW(") ||
            upper.Contains("SELECTCOLUMNS") ||
            upper.Contains("ADDCOLUMNS") ||
            upper.Contains("UNION") ||
            upper.Contains("CROSSJOIN"))
        {
            return TableExpressionRisk.Low;
        }

        // MEDIUM RISK: Expressions that may force evaluation paths with volatile dependencies
        if (upper.Contains("SUMMARIZECOLUMNS") ||
            upper.Contains("FILTER"))
        {
            return TableExpressionRisk.Medium;
        }

        // Default: Low risk — TOM is the authoritative validator for everything else.
        // The medium-risk gate was designed for ABIS-guarded environments; in standalone
        // mode TOM validates all expressions during SaveChanges and surface errors directly.
        return TableExpressionRisk.Low;
    }
    
    private string RemoveComments(string expression)
    {
        // Remove single-line comments (// ...)
        // Remove multi-line comments (/* ... */)
        // Simple implementation - remove // comments
        var lines = expression.Split('\n');
        var cleanedLines = new List<string>();
        
        foreach (var line in lines)
        {
            var commentIndex = line.IndexOf("//", StringComparison.Ordinal);
            if (commentIndex >= 0)
            {
                cleanedLines.Add(line.Substring(0, commentIndex));
            }
            else
            {
                cleanedLines.Add(line);
            }
        }
        
        return string.Join("\n", cleanedLines);
    }
}

