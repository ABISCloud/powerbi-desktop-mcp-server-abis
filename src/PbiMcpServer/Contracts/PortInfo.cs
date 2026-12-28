namespace PbiMcpServer.Contracts;

/// <summary>
/// Information about a Power BI Desktop Analysis Services instance
/// </summary>
public class PortInfo
{
    public string Server { get; set; } = string.Empty; // e.g., "localhost:63473"
    public int Port { get; set; }
    public List<string> Databases { get; set; } = new();
    public DateTime? LastModified { get; set; }
    public string? WorkspacePath { get; set; }
    public bool IsConnected { get; set; }
    
    // Note: WorkspacePath IS the source of truth - it contains the complete expanded TMDL model
    // The workspace folder contains: DataModel, database.json, definition.xml, layout, partition data,
    // all tables, measures, relationships in TOM form, and everything the engine uses internally.
    // PBIX file path is not needed - the workspace folder is the canonical model representation.
}

/// <summary>
/// Request to connect to a specific server/port
/// </summary>
public class ConnectRequest
{
    public string Server { get; set; } = string.Empty; // e.g., "localhost:63473" or just "63473"
    public string? Database { get; set; }
}

/// <summary>
/// Response from connection operation
/// </summary>
public class ConnectResponse
{
    public bool Success { get; set; }
    public string Server { get; set; } = string.Empty;
    public List<string> Databases { get; set; } = new();
    public string? Message { get; set; }
    public string? Error { get; set; }
    public string? Warning { get; set; }
    
    /// <summary>
    /// The cached ABIS workspace ID from CurrentWorkspaceService.
    /// Set if abis_get_current_workspace was called before connect_model.
    /// </summary>
    public string? CachedWorkspaceId { get; set; }
    
    /// <summary>
    /// The cached model path from ABIS workspace context.
    /// Use this to verify the TOM connection matches the intended workspace.
    /// </summary>
    public string? CachedModelPath { get; set; }
    // Note: PbipProject property removed - PBIP support removed (runtime-only model)
}

