namespace PbiMcpServer.Services.Write;

/// <summary>
/// Configuration for the write engine
/// </summary>
public class WriteEngineConfiguration
{
    /// <summary>
    /// Connection reuse mode for performance vs safety tradeoff
    /// </summary>
    public ConnectionReuseMode ConnectionReuseMode { get; set; } = ConnectionReuseMode.PerOperation;
    
    /// <summary>
    /// Write engine version to use
    /// </summary>
    public WriteEngineVersion EngineVersion { get; set; } = WriteEngineVersion.V2;
    
    /// <summary>
    /// Queue inactivity threshold for cleanup
    /// </summary>
    public TimeSpan QueueInactivityThreshold { get; set; } = TimeSpan.FromMinutes(30);
    
    /// <summary>
    /// Enable TMSL generation fallback for read-only connections
    /// </summary>
    public bool EnableTmslFallback { get; set; } = true;
    
    /// <summary>
    /// Enable TMDL manipulation for PBIP projects
    /// </summary>
    public bool EnableTmdlManipulation { get; set; } = true;
}

/// <summary>
/// Connection reuse mode
/// </summary>
public enum ConnectionReuseMode
{
    /// <summary>
    /// Safe default: New Server + Model per operation
    /// </summary>
    PerOperation,
    
    /// <summary>
    /// Optimized: Reuse Server, but always get fresh Model
    /// </summary>
    PerDataset
}

/// <summary>
/// Write engine version
/// </summary>
public enum WriteEngineVersion
{
    /// <summary>
    /// Legacy engine (current implementation)
    /// </summary>
    V1,
    
    /// <summary>
    /// New architecture (this proposal)
    /// </summary>
    V2
}

