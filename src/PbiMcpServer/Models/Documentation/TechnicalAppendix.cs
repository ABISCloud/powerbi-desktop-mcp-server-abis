using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Root payload for the technical appendix (JSON) that holds full code artifacts.
/// </summary>
public sealed class TechnicalAppendix
{
    /// <summary>
    /// Optional JSON schema reference (e.g., https://schemas.abis/technical-appendix.json).
    /// </summary>
    [JsonPropertyName("$schema")]
    public string? Schema { get; set; }

    /// <summary>
    /// Document version (e.g., "4.0").
    /// </summary>
    public string Version { get; set; } = "4.0";

    /// <summary>
    /// UTC timestamp when the appendix was generated.
    /// </summary>
    public DateTime GeneratedAt { get; set; }

    /// <summary>
    /// Basic model metadata captured at generation time.
    /// </summary>
    public TechnicalAppendixModelInfo Model { get; set; } = new();

    public List<TechnicalMeasure> Measures { get; set; } = new();

    public List<TechnicalCalculatedColumn> CalculatedColumns { get; set; } = new();

    public List<TechnicalCalculatedTable> CalculatedTables { get; set; } = new();

    public List<TechnicalPowerQuery> PowerQuery { get; set; } = new();

    public List<TechnicalRlsRole> RlsRoles { get; set; } = new();

    /// <summary>
    /// Full DBML schema representing the data model structure.
    /// </summary>
    public string? Dbml { get; set; }
}

public sealed class TechnicalAppendixModelInfo
{
    public string? DatabaseId { get; set; }
    public string? ModelName { get; set; }
    public int? CompatibilityLevel { get; set; }
    public string? DefaultCulture { get; set; }
}

public sealed class TechnicalMeasure
{
    public string Name { get; set; } = string.Empty;
    public string Table { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
    public string DisplayFolder { get; set; } = string.Empty;
    public string FormatString { get; set; } = string.Empty;
    public bool IsHidden { get; set; }
}

public sealed class TechnicalCalculatedColumn
{
    public string Name { get; set; } = string.Empty;
    public string Table { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
    public bool IsHidden { get; set; }
    public string FormatString { get; set; } = string.Empty;
}

public sealed class TechnicalCalculatedTable
{
    public string Name { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
}

public sealed class TechnicalPowerQuery
{
    public string Table { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
    public string StorageMode { get; set; } = string.Empty;
}

public sealed class TechnicalRlsRole
{
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public List<TechnicalRlsFilter> Filters { get; set; } = new();
}

public sealed class TechnicalRlsFilter
{
    public string Table { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
}

