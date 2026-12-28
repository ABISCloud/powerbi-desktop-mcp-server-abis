using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.BestPractices;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Documentation;

namespace PbiMcpServer.Services.BestPractices;

public interface IBpaSuggestionEnrichmentService
{
    Task<BpaSuggestionEnrichmentResult> EnrichAsync(
        BpaEvaluationResult bpaResult,
        CancellationToken cancellationToken = default);
}

public sealed class BpaSuggestionEnrichmentService : IBpaSuggestionEnrichmentService
{
    private const int MaxEnrichmentsPerBatch = 100;

    private readonly AbisBridgeClient _abisBridgeClient;
    private readonly IWorkspaceContextResolver _workspaceContextResolver;
    private readonly ILogger<BpaSuggestionEnrichmentService>? _logger;

    public BpaSuggestionEnrichmentService(
        AbisBridgeClient abisBridgeClient,
        IWorkspaceContextResolver workspaceContextResolver,
        ILogger<BpaSuggestionEnrichmentService>? logger = null)
    {
        _abisBridgeClient = abisBridgeClient ?? throw new ArgumentNullException(nameof(abisBridgeClient));
        _workspaceContextResolver = workspaceContextResolver ?? throw new ArgumentNullException(nameof(workspaceContextResolver));
        _logger = logger;
    }

    public async Task<BpaSuggestionEnrichmentResult> EnrichAsync(
        BpaEvaluationResult bpaResult,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bpaResult);

        if (bpaResult.Violations.Count == 0)
        {
            return new BpaSuggestionEnrichmentResult
            {
                Success = true,
                EnrichedCount = 0,
                SkippedCount = 0
            };
        }

        WorkspaceContext context;
        try
        {
            context = await _workspaceContextResolver.GetFullContextAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new BpaSuggestionEnrichmentResult
            {
                Success = false,
                Error = $"ABIS workspace context unavailable: {ex.Message}"
            };
        }

        var enrichments = new List<AbisGraphEnrichment>();
        var skipped = 0;

        foreach (var violation in bpaResult.Violations)
        {
            var isRelationship = string.Equals(violation.ObjectType, "Relationship", StringComparison.OrdinalIgnoreCase);
            var entityType = isRelationship ? "edge" : "node";
            var entityId = isRelationship
                ? await ResolveEdgeIdAsync(context.WorkspaceId, violation, cancellationToken).ConfigureAwait(false)
                : await ResolveNodeIdAsync(context.WorkspaceId, violation, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(entityId))
            {
                skipped++;
                continue;
            }

            var aiProperty = JsonSerializer.Serialize(new
            {
                ruleId = violation.RuleId,
                ruleName = violation.RuleName,
                severity = violation.Severity,
                severityLabel = SeverityLabel(violation.Severity),
                category = violation.Category,
                description = violation.Description,
                objectType = violation.ObjectType,
                objectName = violation.ObjectName,
            });

            enrichments.Add(new AbisGraphEnrichment
            {
                EntityId = entityId,
                EntityType = entityType,
                AiProperty = aiProperty,
                AiTags = new List<string>
                {
                    "bpa:suggestion",
                    isRelationship ? "bpa:edge_suggestion" : "bpa:node_suggestion",
                    $"bpa:{ToTag(violation.Category)}",
                    $"bpa:severity_{violation.Severity}",
                    $"bpa:rule_{ToTag(violation.RuleId)}",
                },
            });
        }

        if (enrichments.Count == 0)
        {
            return new BpaSuggestionEnrichmentResult
            {
                Success = true,
                EnrichedCount = 0,
                SkippedCount = skipped,
                WorkspaceId = context.WorkspaceId,
                GraphId = context.GraphId,
            };
        }

        var enrichedCount = 0;
        for (var i = 0; i < enrichments.Count; i += MaxEnrichmentsPerBatch)
        {
            var batch = enrichments.Skip(i).Take(MaxEnrichmentsPerBatch).ToList();
            var request = new AbisGraphEnrichRequest
            {
                WorkspaceId = context.WorkspaceId,
                GraphId = context.GraphId,
                Operation = "write",
                AgentHint = "analyze_best_practices",
                Enrichments = batch,
            };

            if (!string.Equals(request.Operation, "write", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "BpaSuggestionEnrichmentService is append-only and may only use Operation=write.");
            }

            var response = await _abisBridgeClient.EnrichGraphNodesWriteAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.Success)
            {
                return new BpaSuggestionEnrichmentResult
                {
                    Success = false,
                    EnrichedCount = enrichedCount,
                    SkippedCount = skipped,
                    WorkspaceId = context.WorkspaceId,
                    GraphId = context.GraphId,
                    Error = response.Error ?? response.Warning ?? "ABIS graph enrich-nodes request failed."
                };
            }

            enrichedCount += batch.Count;
        }

        _logger?.LogInformation(
            "BPA suggestions enriched to ABIS graph. WorkspaceId={WorkspaceId}, GraphId={GraphId}, Enriched={Enriched}, Skipped={Skipped}",
            context.WorkspaceId,
            context.GraphId,
            enrichedCount,
            skipped);

        return new BpaSuggestionEnrichmentResult
        {
            Success = true,
            EnrichedCount = enrichedCount,
            SkippedCount = skipped,
            WorkspaceId = context.WorkspaceId,
            GraphId = context.GraphId,
        };
    }

    private async Task<string?> ResolveNodeIdAsync(
        string workspaceId,
        BpaViolation violation,
        CancellationToken cancellationToken)
    {
        var request = new AbisGraphQueryRequest
        {
            WorkspaceId = workspaceId,
            EntityType = "node",
            NodeType = NormalizeNodeType(violation.ObjectType),
            PropertyFilters = new List<AbisGraphPropertyFilter>
            {
                new()
                {
                    Namespace = string.Empty,
                    Key = "name",
                    Operator = "=",
                    Value = violation.ObjectName
                }
            },
            Limit = 1
        };

        var result = await _abisBridgeClient.QueryGraphAsync(request, cancellationToken).ConfigureAwait(false);
        if (!result.Success || result.Data is null)
        {
            return null;
        }

        return ExtractFirstNodeId(result.Data);
    }

    private async Task<string?> ResolveEdgeIdAsync(
        string workspaceId,
        BpaViolation violation,
        CancellationToken cancellationToken)
    {
        var request = new AbisGraphQueryRequest
        {
            WorkspaceId = workspaceId,
            EntityType = "edge",
            EdgeType = "relationship",
            PropertyFilters = new List<AbisGraphPropertyFilter>
            {
                new()
                {
                    Namespace = string.Empty,
                    Key = "name",
                    Operator = "=",
                    Value = violation.ObjectName
                }
            },
            Limit = 1
        };

        var result = await _abisBridgeClient.QueryGraphAsync(request, cancellationToken).ConfigureAwait(false);
        if (!result.Success || result.Data is null)
        {
            return null;
        }

        return ExtractFirstEdgeId(result.Data);
    }

    private static string? ExtractFirstNodeId(JsonNode dataNode)
    {
        if (dataNode["nodes"] is not JsonArray nodes || nodes.Count == 0)
        {
            return null;
        }

        var firstNode = nodes[0];
        return firstNode?["id"]?.GetValue<string>();
    }

    private static string? ExtractFirstEdgeId(JsonNode dataNode)
    {
        if (dataNode["edges"] is not JsonArray edges || edges.Count == 0)
        {
            return null;
        }

        var firstEdge = edges[0];
        return firstEdge?["id"]?.GetValue<string>();
    }

    private static string NormalizeNodeType(string objectType)
    {
        if (string.Equals(objectType, "Measure", StringComparison.OrdinalIgnoreCase)) return "Measure";
        if (string.Equals(objectType, "Column", StringComparison.OrdinalIgnoreCase)) return "Column";
        if (string.Equals(objectType, "Table", StringComparison.OrdinalIgnoreCase)) return "Table";
        return objectType;
    }

    private static string ToTag(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "unknown";
        return input.Trim().ToLowerInvariant().Replace(' ', '_');
    }

    private static string SeverityLabel(int severity) => severity switch
    {
        1 => "Low",
        2 => "Minor",
        3 => "Important",
        4 => "Critical",
        5 => "Blocker",
        _ => "Unknown",
    };
}
