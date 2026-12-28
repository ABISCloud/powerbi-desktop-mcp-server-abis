using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Domain;

/// <summary>
/// Extracts data source metadata from Power Query M-code to support domain detection and documentation.
/// </summary>
public sealed class PowerQuerySourceScanner
{
    private const int SnippetLength = 200;

    private readonly IReadOnlyList<CompiledPattern> _compiledPatterns;

    public PowerQuerySourceScanner(AutodocEnrichmentConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        config.ValidateOrThrow();

        _compiledPatterns = CompilePatterns(config);
        if (_compiledPatterns.Count == 0)
        {
            throw new InvalidOperationException("AutoDoc enrichment config is invalid: connectors library compiled to 0 patterns.");
        }
    }

    public IReadOnlyList<DataSourceInfo> Extract(ModelMetadata metadata)
    {
        if (metadata == null) throw new ArgumentNullException(nameof(metadata));

        var results = new List<DataSourceInfo>();

        foreach (var table in metadata.Tables)
        {
            foreach (var partition in table.Partitions.Where(p => !string.IsNullOrWhiteSpace(p.MExpression)))
            {
                var m = partition.MExpression!;
                var rawSnippet = m.Length > SnippetLength ? m[..SnippetLength] + "..." : m;

                foreach (var pattern in _compiledPatterns)
                {
                    var match = pattern.Regex.Match(m);
                    if (!match.Success)
                    {
                        continue;
                    }

                    var target = ExtractGroupValueOrThrow(
                        match,
                        pattern.TargetGroup,
                        $"Connector '{pattern.ConnectorId}' matched but the target group '{pattern.TargetGroup}' was not captured.");

                    string? database = null;
                    if (!string.IsNullOrWhiteSpace(pattern.DatabaseGroup))
                    {
                        database = ExtractOptionalGroupValue(match, pattern.DatabaseGroup!);
                    }

                    results.Add(new DataSourceInfo(
                        TableName: table.Name,
                        SourceType: pattern.DisplayName,
                        ConnectionTarget: target,
                        Database: database,
                        AuthMethod: pattern.AuthMethod,
                        RawMCodeSnippet: rawSnippet).Validate());
                }
            }
        }

        return results;
    }

    private static IReadOnlyList<CompiledPattern> CompilePatterns(AutodocEnrichmentConfig config)
    {
        var patterns = new List<CompiledPattern>();

        foreach (var connector in config.Connectors.Definitions)
        {
            foreach (var p in connector.Patterns)
            {
                patterns.Add(new CompiledPattern(
                    ConnectorId: connector.Id,
                    DisplayName: connector.DisplayName,
                    Regex: new Regex(p.Regex, RegexOptions.IgnoreCase | RegexOptions.Compiled),
                    TargetGroup: p.TargetGroup,
                    DatabaseGroup: p.DatabaseGroup,
                    AuthMethod: p.AuthMethod));
            }
        }

        return patterns;
    }

    private static string ExtractGroupValueOrThrow(Match match, string groupName, string errorMessage)
    {
        var group = match.Groups[groupName];
        if (group == null || !group.Success)
        {
            throw new InvalidOperationException(errorMessage);
        }

        var value = group.Value.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(errorMessage);
        }

        return value;
    }

    private static string? ExtractOptionalGroupValue(Match match, string groupName)
    {
        var group = match.Groups[groupName];
        if (group == null || !group.Success)
        {
            return null;
        }

        var value = group.Value.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private sealed record CompiledPattern(
        string ConnectorId,
        string DisplayName,
        Regex Regex,
        string TargetGroup,
        string? DatabaseGroup,
        string? AuthMethod);
}
