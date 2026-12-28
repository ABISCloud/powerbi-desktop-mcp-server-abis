namespace PbiMcpServer.Services.Connection;

/// <summary>
/// Model health states for the state machine
/// </summary>
public enum ModelHealthState
{
    /// <summary>
    /// Normal operations, all capabilities allowed (subject to risk classification)
    /// </summary>
    Clean,
    
    /// <summary>
    /// Last operation failed (non-poison), allow safe operations
    /// </summary>
    Dirty,
    
    /// <summary>
    /// Engine instability detected, block writes, allow reads
    /// </summary>
    Poisoned,
    
    /// <summary>
    /// Model corruption confirmed, block all writes, allow safe reads only
    /// </summary>
    Frozen
}

