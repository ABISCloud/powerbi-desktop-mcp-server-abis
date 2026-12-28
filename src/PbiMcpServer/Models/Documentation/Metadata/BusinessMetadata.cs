using System.Text.Json.Serialization;

namespace PbiMcpServer.Models.Documentation.Metadata;

public class BusinessMetadata
{
    public string? Version { get; set; }

    [JsonPropertyName("tables")]
    public Dictionary<string, TableMetadata> Tables { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("reports")]
    public Dictionary<string, ReportMetadata> Reports { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class TableMetadata
{
    public string? Description { get; set; }
    public Dictionary<string, ColumnMetadata> Columns { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<MissingElementMetadata> MissingElements { get; set; } = new();
}

public class ColumnMetadata
{
    public string? BusinessMeaning { get; set; }
    public string? DecisionImpact { get; set; }
    public string? Scope { get; set; }
    public string? UsedBy { get; set; }
}

public class MissingElementMetadata
{
    public string ElementType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string WhyNeeded { get; set; } = string.Empty;
    public string? DecisionImpact { get; set; }
}

public class ReportMetadata
{
    public string? Description { get; set; }
    public Dictionary<string, ReportPageMetadata> Pages { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class ReportPageMetadata
{
    public string? Description { get; set; }
    public string? Audience { get; set; }
    public string? Decisions { get; set; }
    public List<string>? KeyVisuals { get; set; }
}

public class ReportCompleteness
{
    public bool HasToonSlice { get; set; }
    public int? PageCount { get; set; }
    public int? VisualCount { get; set; }
    public bool HasMetadata { get; set; }
    public double Score { get; set; }
    public List<string> Missing { get; set; } = new();
}

public class DescriptionCoverage
{
    public int TotalTables { get; set; }
    public int DescribedTables { get; set; }
    public int TotalColumns { get; set; }
    public int DescribedColumns { get; set; }
    public int TotalMeasures { get; set; }
    public int DescribedMeasures { get; set; }
    public List<string> TablesMissingDescriptions { get; set; } = new();
    public List<string> ColumnsMissingDescriptions { get; set; } = new();
    public List<string> MeasuresMissingDescriptions { get; set; } = new();

    [JsonIgnore]
    public double TableDescriptionPercentage => TotalTables == 0 ? 0 : Math.Round((double)DescribedTables / TotalTables * 100, 1);

    [JsonIgnore]
    public double ColumnDescriptionPercentage => TotalColumns == 0 ? 0 : Math.Round((double)DescribedColumns / TotalColumns * 100, 1);

    [JsonIgnore]
    public double MeasureDescriptionPercentage => TotalMeasures == 0 ? 0 : Math.Round((double)DescribedMeasures / TotalMeasures * 100, 1);

    [JsonIgnore]
    public double OverallPercentage
    {
        get
        {
            var total = TotalTables + TotalColumns + TotalMeasures;
            var described = DescribedTables + DescribedColumns + DescribedMeasures;
            return total == 0 ? 0 : Math.Round((double)described / total * 100, 1);
        }
    }

    /// <summary>
    /// Returns true if any tables, columns, or measures are missing descriptions.
    /// AI description generation is triggered when this is true.
    /// </summary>
    [JsonIgnore]
    public bool HasMissingDescriptions =>
        TablesMissingDescriptions.Count > 0 ||
        ColumnsMissingDescriptions.Count > 0 ||
        MeasuresMissingDescriptions.Count > 0;
}

/// <summary>
/// Generated description with confidence level and reasoning
/// </summary>
public class GeneratedDescription
{
    public string TableName { get; set; } = string.Empty;
    public string? ColumnName { get; set; }
    public string? MeasureName { get; set; }
    public string Description { get; set; } = string.Empty;
    public DescriptionConfidence Confidence { get; set; } = DescriptionConfidence.Low;
    public string Reasoning { get; set; } = string.Empty;
}

/// <summary>
/// Confidence level for generated descriptions
/// </summary>
public enum DescriptionConfidence
{
    High,
    Medium,
    Low
}

/// <summary>
/// Result of description generation process
/// </summary>
public class DescriptionGenerationResult
{
    public List<GeneratedDescription> Tables { get; set; } = new();
    public List<GeneratedDescription> Columns { get; set; } = new();
    public List<GeneratedDescription> Measures { get; set; } = new();
    
    public DescriptionCoverageSummary CoverageBefore { get; set; } = new();
    public DescriptionCoverageSummary CoverageAfter { get; set; } = new();
    
    public int TotalGenerated => Tables.Count + Columns.Count + Measures.Count;
}

/// <summary>
/// Summary of description coverage for before/after comparison
/// </summary>
public class DescriptionCoverageSummary
{
    public double Tables { get; set; }
    public double Columns { get; set; }
    public double Measures { get; set; }
    public double Overall { get; set; }
}

/// <summary>
/// Payload for write_model_descriptions agent action
/// </summary>
public class AgentActionPayload
{
    public string Tool { get; set; } = "write_model_descriptions";
    public WriteDescriptionsParams Params { get; set; } = new();
    public string UserPrompt { get; set; } = string.Empty;
}

/// <summary>
/// Parameters for write_model_descriptions tool
/// </summary>
public class WriteDescriptionsParams
{
    public bool Confirm { get; set; } = true;
    public bool OverwriteExisting { get; set; } = false;
    public List<TableDescriptionPayload> Tables { get; set; } = new();
    public List<ColumnDescriptionPayload> Columns { get; set; } = new();
    public List<MeasureDescriptionPayload> Measures { get; set; } = new();
}

public class TableDescriptionPayload
{
    public string TableName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class ColumnDescriptionPayload
{
    public string TableName { get; set; } = string.Empty;
    public string ColumnName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class MeasureDescriptionPayload
{
    public string TableName { get; set; } = string.Empty;
    public string MeasureName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}
