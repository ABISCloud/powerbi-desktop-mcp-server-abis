using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// In-memory cache for AnalysisContext shared state with expiration.
/// Model references are NOT stored; callers must reattach live TOM model.
/// </summary>
public class AnalysisContextCache
{
    private readonly ConcurrentDictionary<string, CachedContext> _cache = new();
    private readonly TimeSpan _expiration = TimeSpan.FromMinutes(30);
    private CachedContext? _latest;

    public void Store(string workspaceId, string graphId, Models.Documentation.AnalysisContext context)
    {
        if (string.IsNullOrWhiteSpace(workspaceId) || string.IsNullOrWhiteSpace(graphId))
        {
            return;
        }

        var key = BuildKey(workspaceId, graphId);
        var entry = new CachedContext
        {
            WorkspaceId = workspaceId,
            GraphId = graphId,
            SharedState = new Dictionary<string, object>(context.SharedState),
            StoredAt = DateTime.UtcNow
        };

        _cache[key] = entry;
        _latest = entry;
    }

    public Models.Documentation.AnalysisContext? Retrieve(string workspaceId, string graphId)
    {
        if (string.IsNullOrWhiteSpace(workspaceId) || string.IsNullOrWhiteSpace(graphId))
        {
            return null;
        }

        var key = BuildKey(workspaceId, graphId);
        if (_cache.TryGetValue(key, out var cached))
        {
            if (IsExpired(cached))
            {
                _cache.TryRemove(key, out _);
                return null;
            }

            var ctx = new Models.Documentation.AnalysisContext();
            foreach (var kvp in cached.SharedState)
            {
                ctx.SharedState[kvp.Key] = kvp.Value;
            }
            return ctx;
        }

        return null;
    }

    public Models.Documentation.AnalysisContext? RetrieveLatest()
    {
        var cached = _latest;
        if (cached == null || IsExpired(cached))
        {
            return null;
        }

        var ctx = new Models.Documentation.AnalysisContext();
        foreach (var kvp in cached.SharedState)
        {
            ctx.SharedState[kvp.Key] = kvp.Value;
        }

        return ctx;
    }

    private bool IsExpired(CachedContext ctx) => DateTime.UtcNow - ctx.StoredAt > _expiration;

    private static string BuildKey(string workspaceId, string graphId) => $"{workspaceId}::{graphId}";

    private class CachedContext
    {
        public string WorkspaceId { get; set; } = string.Empty;
        public string GraphId { get; set; } = string.Empty;
        public Dictionary<string, object> SharedState { get; set; } = new();
        public DateTime StoredAt { get; set; }
    }
}

