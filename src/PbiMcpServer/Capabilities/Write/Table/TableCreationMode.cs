namespace PbiMcpServer.Capabilities.Write.Table;

/// <summary>
/// Defines the creation mode for table operations.
/// Determines whether TOM or MCP owns the schema definition.
/// </summary>
public enum TableCreationMode
{
    /// <summary>
    /// Free DAX calculated table - user provides arbitrary DAX expression.
    /// TOM owns schema inference.
    /// </summary>
    CalculatedTableFreeDax,

    /// <summary>
    /// Synthetic/declarative DataTable - user provides structural spec.
    /// MCP owns schema and generates DAX as implementation detail.
    /// </summary>
    SyntheticDataTable
}

