using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Extracts business context from ABIS workspace slice.
/// Returns concise domain and purpose information.
/// </summary>
public class BusinessContextExtractor
{
    /// <summary>
    /// Backward-compatible extraction that only uses the workspace slice.
    /// </summary>
    public BusinessContext ExtractBusinessContext(string tableName, JsonNode? workspaceSlice) =>
        ExtractBusinessContext(tableName, workspaceSlice, null);

    /// <summary>
    /// Extracts business context for a table using all available rich context.
    /// </summary>
    public BusinessContext ExtractBusinessContext(
        string tableName,
        JsonNode? analysisContext,
        JsonNode? codeQualityContext)
    {
        var context = new BusinessContext
        {
            Domain = InferDomain(tableName),
            IsAvailable = analysisContext != null || codeQualityContext != null
        };

        if (analysisContext != null)
        {
            PopulateStakeholderPerspectives(context, analysisContext);
            PopulateClassifications(context, tableName, analysisContext);
            PopulateCompressionMetrics(context, tableName, analysisContext);
        }

        if (codeQualityContext != null)
        {
            PopulateQualityMetrics(context, tableName, codeQualityContext);
        }

        return context;
    }
    
    private static void PopulateStakeholderPerspectives(BusinessContext context, JsonNode analysisContext)
    {
        var perspectivesNode = analysisContext["sharedState"]?["businessCaseAssessment"]?["stakeholderPerspectives"] as JsonArray;
        if (perspectivesNode == null) return;

        foreach (var node in perspectivesNode)
        {
            if (node == null) continue;
            var perspective = new StakeholderPerspective
            {
                Role = node["role"]?.GetValue<string>() ?? string.Empty,
                RoleFocus = node["roleFocus"]?.GetValue<string>(),
                KeyDataFocus = ParseStringArray(node["keyDataFocus"]),
                DecisionCapabilities = ParseStringArray(node["decisionCapabilities"]),
                UnmetNeeds = ParseStringArray(node["unmetNeeds"]),
                ProposedEnhancements = ParseStringArray(node["proposedEnhancements"])
            };
            context.Perspectives.Add(perspective);
        }
    }

    private static void PopulateClassifications(BusinessContext context, string tableName, JsonNode analysisContext)
    {
        var reportingCapabilities = analysisContext["sharedState"]?["businessCaseAssessment"]?["currentState"]?["reportingCapabilities"];
        if (reportingCapabilities != null)
        {
            AddClassification(reportingCapabilities["factTables"] as JsonArray, "Fact", tableName, context);
            AddClassification(reportingCapabilities["dimensionTables"] as JsonArray, "Dimension", tableName, context);
            AddClassification(reportingCapabilities["calculatedTables"] as JsonArray, "Calculated", tableName, context);
        }

        if (context.TableClassifications.TryGetValue(tableName, out var classification))
        {
            context.TableDescriptions[tableName] = classification switch
            {
                "Fact" => "Core transactional data for analysis.",
                "Dimension" => "Reference dimension enabling slicing and grouping.",
                "Calculated" => "Calculated table derived for reporting convenience.",
                _ => "Business data for reporting."
            };
        }
    }

    private static void PopulateCompressionMetrics(BusinessContext context, string tableName, JsonNode analysisContext)
    {
        var tables = analysisContext["compressionSummary"]?["tables"] as JsonArray;
        if (tables == null) return;

        foreach (var tableNode in tables)
        {
            if (tableNode?["tableName"]?.GetValue<string>()?.Equals(tableName, StringComparison.OrdinalIgnoreCase) != true)
                continue;

            context.RowCount = tableNode["rowCount"]?.GetValue<long?>();
            context.SizeMb = tableNode["sizeMb"]?.GetValue<double?>();
            break;
        }
    }

    private static void PopulateQualityMetrics(BusinessContext context, string tableName, JsonNode codeQualityContext)
    {
        var tables = codeQualityContext["codeQualityAnalysis"]?["tables"] as JsonArray;
        if (tables == null) return;

        foreach (var node in tables)
        {
            if (node?["tableName"]?.GetValue<string>()?.Equals(tableName, StringComparison.OrdinalIgnoreCase) != true)
                continue;

            var maintainability = node["maintainability"];
            var score = maintainability?["score"]?.GetValue<double?>();
            var level = maintainability?["level"]?.GetValue<string>();

            if (score != null)
            {
                context.MaintainabilityScores[tableName] = score.Value;
            }

            if (!string.IsNullOrWhiteSpace(level))
            {
                context.QualityLevels[tableName] = level!;
            }

            break;
        }
    }

    /// <summary>
    /// Infers concise business domain from table name.
    /// </summary>
    private string InferDomain(string tableName)
    {
        var name = tableName.ToLower();
        
        if (Regex.IsMatch(name, @"labware|lims|lab|sample|test|result|bio|pharma"))
            return "QC";
        if (Regex.IsMatch(name, @"sales|revenue|order|customer|invoice"))
            return "Sales";
        if (Regex.IsMatch(name, @"inventory|stock|warehouse|product|sku"))
            return "Inventory";
        if (Regex.IsMatch(name, @"hr|employee|payroll|staff"))
            return "HR";
        if (Regex.IsMatch(name, @"finance|accounting|ledger|budget"))
            return "Finance";
        if (Regex.IsMatch(name, @"supply|procurement|vendor|purchase"))
            return "Supply Chain";
        if (Regex.IsMatch(name, @"production|manufacturing|quality"))
            return "Manufacturing";
        if (Regex.IsMatch(name, @"marketing|campaign|lead|prospect"))
            return "Marketing";
        
        return "Operations";
    }

    private static List<string> ParseStringArray(JsonNode? node)
    {
        if (node is not JsonArray array) return new List<string>();
        return array
            .Select(n => n?.GetValue<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .ToList();
    }

    private static void AddClassification(JsonArray? array, string classification, string tableName, BusinessContext context)
    {
        if (array == null) return;
        foreach (var entry in array)
        {
            var name = entry?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!context.TableClassifications.ContainsKey(name))
            {
                context.TableClassifications[name] = classification;
            }

            if (name.Equals(tableName, StringComparison.OrdinalIgnoreCase))
            {
                context.TableClassifications[tableName] = classification;
            }
        }
    }
}
