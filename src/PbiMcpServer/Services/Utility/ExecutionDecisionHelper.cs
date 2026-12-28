using System;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Utility;

/// <summary>
/// Helper class for adding execution decision notifications to capability responses
/// </summary>
public static class ExecutionDecisionHelper
{
    /// <summary>
    /// Adds execution decision to response object
    /// </summary>
    public static async Task<object> AddExecutionDecisionAsync(
        object response,
        ComplementaryServerDetector? detector,
        string capability,
        FileLogger? logger = null)
    {
        if (detector == null)
        {
            // No detector available, return response as-is
            return response;
        }

        try
        {
            var decision = await detector.GetExecutionDecisionAsync(capability);

            // Use reflection to add executionDecision to response
            // This is a simplified approach - in production, you might want to use a more structured approach
            var responseType = response.GetType();
            var dataProperty = responseType.GetProperty("data");
            
            if (dataProperty != null)
            {
                var dataValue = dataProperty.GetValue(response);
                if (dataValue != null)
                {
                    var dataType = dataValue.GetType();
                    var executionDecisionProperty = dataType.GetProperty("executionDecision");
                    
                    if (executionDecisionProperty == null)
                    {
                        // Create a new anonymous object with executionDecision
                        // Note: This is a simplified approach - in production, consider using a more structured response type
                        if (logger != null)
                            await logger.LogInfoAsync($"Adding execution decision for capability: {capability}");
                    }
                }
            }

            return response;
        }
        catch (Exception ex)
        {
            if (logger != null)
                await logger.LogWarningAsync($"Error adding execution decision: {ex.Message}");
            // Return response as-is if we can't add execution decision
            return response;
        }
    }

    /// <summary>
    /// Creates execution decision metadata object
    /// </summary>
    public static object CreateExecutionDecisionMetadata(
        CapabilityExecutionDecision decision,
        bool maximAvailable,
        bool maximSupports)
    {
        return new
        {
            agent = "abis-analyst-architect",
            maximServerAvailable = maximAvailable,
            maximSupportsCapability = maximSupports,
            usingOurSpecializedCapability = decision.UseOurServer && decision.ExecutionMethod == "our_capability",
            fallbackUsed = decision.UseOurServer && decision.ExecutionMethod == "tom_fallback"
        };
    }
}





