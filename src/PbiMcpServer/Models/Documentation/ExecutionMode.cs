namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Execution mode for autodoc generation
/// IMPORTANT: Only Full mode is supported. No fallback modes allowed.
/// If ABIS Desktop MCP is unavailable or required slices are missing, the tool FAILS.
/// </summary>
public enum ExecutionMode
{
    /// <summary>
    /// Full documentation mode - includes report analysis (requires ABIS Desktop MCP)
    /// This is the ONLY supported mode. No fallbacks.
    /// </summary>
    Full
}











































