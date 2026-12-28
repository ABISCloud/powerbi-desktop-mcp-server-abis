namespace PbiMcpServer.Contracts;

/// <summary>
/// Model metadata contract
/// </summary>
public class ModelMetadata
{
    public string Name { get; set; } = string.Empty;
    public DateTime? Created { get; set; }
    public DateTime? LastProcessed { get; set; }
    public List<TableMetadata> Tables { get; set; } = new();
    public List<RelationshipMetadata> Relationships { get; set; } = new();
}

public class TableMetadata
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsHidden { get; set; }
    public List<ColumnMetadata> Columns { get; set; } = new();
    public List<MeasureMetadata> Measures { get; set; } = new();
    public List<PartitionMetadata> Partitions { get; set; } = new();
    public List<string> Lineage { get; set; } = new();
}

public class ColumnMetadata
{
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public bool IsKey { get; set; }
    public bool IsHidden { get; set; }
    public string? SortByColumn { get; set; }
    public string? Description { get; set; }
    public string? Expression { get; set; } // For calculated columns
}

public class MeasureMetadata
{
    public string Name { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
    public string? FormatString { get; set; }
    public string? DisplayFolder { get; set; }
    public bool IsHidden { get; set; }
    public string? Description { get; set; }
}

public class PartitionMetadata
{
    public string Name { get; set; } = string.Empty;
    public string? SourceType { get; set; }
    public string Mode { get; set; } = string.Empty;
    public string DataView { get; set; } = string.Empty;
    public string? MExpression { get; set; } // Power Query M expression
}

public class RelationshipMetadata
{
    public string Name { get; set; } = string.Empty;
    public string? FromTable { get; set; }
    public string? FromColumn { get; set; }
    public string? ToTable { get; set; }
    public string? ToColumn { get; set; }
    public bool IsActive { get; set; }
    public string? CrossFilterDirection { get; set; }
}

