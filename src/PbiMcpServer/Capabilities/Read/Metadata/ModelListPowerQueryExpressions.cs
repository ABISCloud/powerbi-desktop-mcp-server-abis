using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// list_powerquery_expressions tool - Returns all Power Query (M) expressions from the model
/// Includes execution decision notification for fallback scenarios
/// </summary>
public class ModelListPowerQueryExpressions : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly ComplementaryServerDetector? _serverDetector;
    private readonly FileLogger? _logger;

    public ModelListPowerQueryExpressions(
        TomMetadataProvider metadataProvider,
        ComplementaryServerDetector? serverDetector = null,
        FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _serverDetector = serverDetector;
        _logger = logger;
    }

    public string Name => "model.listPowerQueryExpressions";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Listing Power Query expressions from Power BI model...", cancellationToken);

            var metadata = _metadataProvider.GetModelMetadata();
            
            var queries = new List<object>();
            
            foreach (var table in metadata.Tables)
            {
                // Get M expressions from partitions
                var mExpressions = table.Partitions
                    .Where(p => !string.IsNullOrWhiteSpace(p.MExpression))
                    .Select(p => p.MExpression!)
                    .Distinct()
                    .ToList();
                
                if (mExpressions.Any())
                {
                    // If multiple partitions have the same expression, we'll use the first one
                    queries.Add(new
                    {
                        table = table.Name,
                        expression = mExpressions.First()
                    });
                }
            }

            // Get execution decision for Power Query operations
            CapabilityExecutionDecision? executionDecision = null;
            if (_serverDetector != null)
            {
                executionDecision = await _serverDetector.GetExecutionDecisionAsync("powerquery");
            }

            var result = new
            {
                queries = queries,
                count = queries.Count,
                executionDecision = executionDecision != null ? new
                {
                    usedOurServer = executionDecision.UseOurServer,
                    reason = executionDecision.UseOurServer 
                        ? (executionDecision.ExecutionMethod == "our_capability" 
                            ? "maxim_available_but_not_supported" 
                            : "maxim_not_available")
                        : "maxim_available_and_supports",
                    userMessage = executionDecision.UserMessage,
                    recommendation = new
                    {
                        message = executionDecision.Recommendation.Message,
                        recommendedServer = executionDecision.Recommendation.RecommendedServer,
                        capabilities = executionDecision.Recommendation.Capabilities,
                        configurationUrl = executionDecision.Recommendation.ConfigurationUrl
                    }
                } : null
            };

            if (_logger != null)
            {
                await _logger.LogInfoAsync($"Found {queries.Count} Power Query expression(s)", cancellationToken);
                if (executionDecision != null)
                {
                    await _logger.LogInfoAsync($"Execution decision: {executionDecision.UserMessage}", cancellationToken);
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to list Power Query expressions: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to list Power Query expressions: {ex.Message}", ex);
        }
    }
}




























