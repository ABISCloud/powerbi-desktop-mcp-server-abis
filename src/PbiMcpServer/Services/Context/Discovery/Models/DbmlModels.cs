using System.Collections.Generic;

namespace PbiMcpServer.Services.Context.Discovery.Models;

/// <summary>
/// Represents a table in DBML format.
/// </summary>
public class DbmlTable
{
    public string Name { get; set; } = string.Empty;
    public List<DbmlColumn> Columns { get; set; } = new();
    public string? Note { get; set; }
}

/// <summary>
/// Represents a column in a DBML table.
/// </summary>
public class DbmlColumn
{
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public bool IsPrimaryKey { get; set; }
    public bool IsNullable { get; set; } = true;
    public string? DefaultValue { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// Represents a relationship in DBML format.
/// </summary>
public class DbmlRelationship
{
    public string FromTable { get; set; } = string.Empty;
    public string FromColumn { get; set; } = string.Empty;
    public string ToTable { get; set; } = string.Empty;
    public string ToColumn { get; set; } = string.Empty;
    
    /// <summary>
    /// Cardinality of the relationship.
    /// - "many-to-one" (>)
    /// - "one-to-many" (<)
    /// - "one-to-one" (-)
    /// </summary>
    public string Cardinality { get; set; } = "many-to-one";
}

