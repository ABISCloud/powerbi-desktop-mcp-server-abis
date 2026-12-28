using System.Linq;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using Microsoft.AnalysisServices.Tabular;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Services.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Enriches column descriptions - simplified, concise output.
/// </summary>
public class DescriptionEnricher
{
    private readonly ILogger<DescriptionEnricher>? _logger;
    private readonly IBusinessMetadataProvider? _metadataProvider;

    public DescriptionEnricher(ILogger<DescriptionEnricher>? logger = null, IBusinessMetadataProvider? metadataProvider = null)
    {
        _logger = logger;
        _metadataProvider = metadataProvider;
    }

    /// <summary>
    /// Returns concise column description.
    /// </summary>
    public string EnrichColumnDescription(TableColumnDetail column, TableAnalysis table, ProcessFlow? processFlow = null)
    {
        // Check for dictionary override first
        var metadataOverride = _metadataProvider?.GetColumnMetadata(table.TableName, column.Name);
        if (!string.IsNullOrWhiteSpace(metadataOverride?.BusinessMeaning))
        {
            return metadataOverride!.BusinessMeaning!;
        }

        // If already has meaningful description, use it
        if (!string.IsNullOrWhiteSpace(column.BusinessMeaning) && 
            column.BusinessMeaning.Length > 20 &&
            !column.BusinessMeaning.Equals("Business data field", StringComparison.OrdinalIgnoreCase))
        {
            return column.BusinessMeaning;
        }

        var columnName = column.Name;
        
        // Handle internal Power BI columns
        if (columnName.StartsWith("RowNumber-", StringComparison.OrdinalIgnoreCase))
        {
            return "Power BI internal row number";
        }
        
        // Handle dummy/placeholder columns
        if (columnName.Equals("dummy", StringComparison.OrdinalIgnoreCase))
        {
            return "Placeholder column";
        }
        
        // Key columns
        if (column.ElementType.Contains("Key", StringComparison.OrdinalIgnoreCase))
        {
            return "Primary key";
        }
        
        // Foreign key pattern
        if (columnName.EndsWith("_ID", StringComparison.OrdinalIgnoreCase) ||
            columnName.EndsWith("_KEY", StringComparison.OrdinalIgnoreCase))
        {
            return "Foreign key reference";
        }
        
        // Date columns
        if (column.DataType.Contains("Date"))
        {
            return "Date field";
        }
        
        // Status columns
        if (columnName.Contains("status", StringComparison.OrdinalIgnoreCase))
        {
            return "Status indicator";
        }
        
        // Default - just use column name as description
        return $"{CleanColumnName(columnName)} field";
    }
    
    /// <summary>
    /// Returns concise decision impact.
    /// </summary>
    public string EnrichDecisionImpact(TableColumnDetail column, TableAnalysis table, ProcessFlow? processFlow = null)
    {
        var metadataOverride = _metadataProvider?.GetColumnMetadata(table.TableName, column.Name);
        if (!string.IsNullOrWhiteSpace(metadataOverride?.DecisionImpact))
        {
            return metadataOverride.DecisionImpact!;
        }

        // Key columns
        if (column.ElementType.Contains("Key", StringComparison.OrdinalIgnoreCase))
            return "Joins";
        
        // Foreign keys
        if (column.Name.EndsWith("_ID", StringComparison.OrdinalIgnoreCase))
            return "Joins";
        
        // Date columns
        if (column.DataType.Contains("Date"))
            return "Time analysis";
        
        // Status columns
        if (column.Name.Contains("status", StringComparison.OrdinalIgnoreCase))
            return "Filtering";
        
        return "Analysis";
    }
    
    private string CleanColumnName(string columnName)
    {
        return columnName
            .Replace("_", " ")
            .Replace("-", " ")
            .Trim();
    }
}
