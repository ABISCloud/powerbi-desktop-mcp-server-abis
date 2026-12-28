using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using PbiMcpServer.Infrastructure.Resources;

namespace PbiMcpServer.Services.Documentation.Domain;

public class DomainDocumentationLoader
{
    private const string EmbeddedResourceName = "PbiMcpServer.Assets.Metadata.domain_documentation.json";

    private static DomainDocumentationConfig? _cachedConfig;
    private static readonly object CacheLock = new();

    public static DomainDocumentationConfig LoadConfiguration(string? configPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configPath))
        {
            throw new InvalidOperationException("File path loading for domain documentation is disabled; embedded resource is used.");
        }

        lock (CacheLock)
        {
            if (_cachedConfig != null)
            {
                return _cachedConfig;
            }

            try
            {
                var config = EmbeddedJson.DeserializeRequired<DomainDocumentationConfig>(EmbeddedResourceName, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip
                });

                ValidateConfiguration(config);
                _cachedConfig = config;
                return config;
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException(
                    $"Failed to parse domain documentation configuration: {ex.Message}", ex);
            }
        }
    }

    private static void ValidateConfiguration(DomainDocumentationConfig config)
    {
        if (config.Domains == null || !config.Domains.Any())
        {
            throw new InvalidOperationException(
                "Domain documentation configuration must define at least one domain under 'domains'.");
        }

        foreach (var domain in config.Domains)
        {
            var domainId = domain.Key;
            var doc = domain.Value;

            if (doc == null)
            {
                throw new InvalidOperationException(
                    $"Domain '{domainId}' configuration is missing or null.");
            }

            if (doc.Stakeholders == null || !doc.Stakeholders.Any())
            {
                throw new InvalidOperationException(
                    $"Domain '{domainId}' MUST define at least one stakeholder. No defaults are used.");
            }

            foreach (var stakeholder in doc.Stakeholders)
            {
                if (string.IsNullOrWhiteSpace(stakeholder.Role) ||
                    string.IsNullOrWhiteSpace(stakeholder.DecisionPerspective))
                {
                    throw new InvalidOperationException(
                        $"Stakeholder in domain '{domainId}' has missing required fields (Role, DecisionPerspective).");
                }

                if (string.IsNullOrWhiteSpace(stakeholder.WhatTheyMonitor) ||
                    string.IsNullOrWhiteSpace(stakeholder.ModelSupport))
                {
                    throw new InvalidOperationException(
                        $"Stakeholder '{stakeholder.Role}' in domain '{domainId}' must include WhatTheyMonitor and ModelSupport.");
                }
            }

            if (doc.ReportThresholds == null)
            {
                throw new InvalidOperationException(
                    $"Domain '{domainId}' must define reportThresholds.");
            }
        }
    }
}

public class DomainDocumentationConfig
{
    public string Version { get; set; } = string.Empty;
    public IDictionary<string, DocumentationConfig> Domains { get; set; } = new Dictionary<string, DocumentationConfig>(StringComparer.OrdinalIgnoreCase);
}
