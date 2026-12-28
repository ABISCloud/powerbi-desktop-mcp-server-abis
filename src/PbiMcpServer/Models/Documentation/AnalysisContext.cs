using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Shared context for analysis phases
/// </summary>
public class AnalysisContext
{
    public Model Model { get; set; } = null!;
    public AutodocRequest Request { get; set; } = null!;
    public Dictionary<string, object> SharedState { get; } = new();
    
    /// <summary>
    /// Helper method to store data in shared state
    /// </summary>
    public void SetData<T>(string key, T value)
    {
        SharedState[key] = value!;
    }
    
    /// <summary>
    /// Helper method to retrieve data from shared state
    /// </summary>
    public T? GetData<T>(string key) where T : class
    {
        return SharedState.TryGetValue(key, out var value) ? value as T : null;
    }
    
    /// <summary>
    /// Helper method to retrieve value type data from shared state
    /// </summary>
    public T GetDataValue<T>(string key) where T : struct
    {
        if (SharedState.TryGetValue(key, out var value) && value is T typedValue)
        {
            return typedValue;
        }
        return default(T);
    }
    
    /// <summary>
    /// Gets the execution mode (always Full - no fallback modes)
    /// </summary>
    public ExecutionMode GetExecutionMode()
    {
        // Always return Full mode - no fallback modes allowed
        return ExecutionMode.Full;
    }
}
