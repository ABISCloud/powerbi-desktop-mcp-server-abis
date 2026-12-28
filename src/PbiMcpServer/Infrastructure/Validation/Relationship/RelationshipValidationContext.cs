using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Context object containing all information needed for relationship validation
/// </summary>
public class RelationshipValidationContext
{
    public Table FromTable { get; set; } = null!;
    public Table ToTable { get; set; } = null!;
    public Column FromColumn { get; set; } = null!;
    public Column ToColumn { get; set; } = null!;
    public string FromTableName { get; set; } = string.Empty;
    public string ToTableName { get; set; } = string.Empty;
    public string FromColumnName { get; set; } = string.Empty;
    public string ToColumnName { get; set; } = string.Empty;
    public Model Model { get; set; } = null!;
    
    // Relationship configuration being validated
    public string? Cardinality { get; set; }
    public string? CrossFilterDirection { get; set; }
    public bool IsActive { get; set; } = true;
}

























