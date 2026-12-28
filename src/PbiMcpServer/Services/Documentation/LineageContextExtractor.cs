using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Extracts lineage context from ABIS graph lineage slice showing downstream
/// dependencies and impact radius for tables, columns, and measures.
/// </summary>
public class LineageContextExtractor
{
    /// <summary>
    /// Extracts lineage context for a table from ABIS graph lineage slice.
    /// </summary>
    public LineageContext ExtractLineageContext(string tableName, JsonNode? graphLineageSlice)
    {
        var context = new LineageContext { IsAvailable = graphLineageSlice != null };
        
        if (graphLineageSlice == null)
        {
            return context;
        }
        
        try
        {
            // Extract lineage data from slice
            // ABIS graph lineage structure varies - handle both raw and wrapped formats
            var lineageData = graphLineageSlice;
            if (graphLineageSlice["data"] is JsonNode dataNode)
            {
                lineageData = dataNode;
            }
            
            // Extract nodes and edges from graph
            var nodes = lineageData["nodes"] as JsonArray;
            var edges = lineageData["edges"] as JsonArray;
            
            if (nodes == null || edges == null)
            {
                context.IsAvailable = false;
                return context;
            }
            
            // Find the table node
            var tableNode = FindNode(nodes, tableName, "table");
            if (tableNode == null)
            {
                return context;
            }
            
            var tableNodeId = tableNode["id"]?.GetValue<string>();
            if (string.IsNullOrEmpty(tableNodeId))
            {
                return context;
            }
            
            // Find all edges where this table is the source (downstream dependencies)
            var downstreamEdges = edges
                .Where(e => e?["source"]?.GetValue<string>() == tableNodeId)
                .ToList();
            
            // Categorize downstream dependencies
            foreach (var edge in downstreamEdges)
            {
                var targetNodeId = edge?["target"]?.GetValue<string>();
                if (string.IsNullOrEmpty(targetNodeId))
                    continue;
                
                var targetNode = FindNodeById(nodes, targetNodeId);
                if (targetNode == null)
                    continue;
                
                var targetType = targetNode["type"]?.GetValue<string>()?.ToLower();
                var targetName = targetNode["name"]?.GetValue<string>();
                
                if (string.IsNullOrEmpty(targetName))
                    continue;
                
                // Categorize by target type
                switch (targetType)
                {
                    case "measure":
                        context.DependentMeasures.Add(targetName);
                        break;
                    case "column":
                    case "calculatedcolumn":
                        context.DependentColumns.Add(targetName);
                        break;
                    case "table":
                    case "calculatedtable":
                        context.DependentTables.Add(targetName);
                        break;
                }
            }
            
            // Calculate impact radius (total downstream entities)
            context.ImpactRadius = context.DependentMeasures.Count + 
                                   context.DependentColumns.Count + 
                                   context.DependentTables.Count;
            
            // Extract impacted dashboards/reports (if available in lineage metadata)
            context.ImpactedDashboards = ExtractImpactedDashboards(lineageData, tableNodeId);
            
        }
        catch (Exception)
        {
            // Silently fail - lineage context is optional enhancement
            context.IsAvailable = false;
        }
        
        return context;
    }
    
    /// <summary>
    /// Extracts lineage context for a column.
    /// </summary>
    public LineageContext ExtractColumnLineageContext(string tableName, string columnName, JsonNode? graphLineageSlice)
    {
        var context = new LineageContext { IsAvailable = graphLineageSlice != null };
        
        if (graphLineageSlice == null)
        {
            return context;
        }
        
        try
        {
            var lineageData = graphLineageSlice;
            if (graphLineageSlice["data"] is JsonNode dataNode)
            {
                lineageData = dataNode;
            }
            
            var nodes = lineageData["nodes"] as JsonArray;
            var edges = lineageData["edges"] as JsonArray;
            
            if (nodes == null || edges == null)
            {
                return context;
            }
            
            // Find column node
            var columnNode = FindNode(nodes, $"{tableName}.{columnName}", "column");
            if (columnNode == null)
            {
                return context;
            }
            
            var columnNodeId = columnNode["id"]?.GetValue<string>();
            if (string.IsNullOrEmpty(columnNodeId))
            {
                return context;
            }
            
            // Find downstream dependencies
            var downstreamEdges = edges
                .Where(e => e?["source"]?.GetValue<string>() == columnNodeId)
                .ToList();
            
            foreach (var edge in downstreamEdges)
            {
                var targetNodeId = edge?["target"]?.GetValue<string>();
                if (string.IsNullOrEmpty(targetNodeId))
                    continue;
                
                var targetNode = FindNodeById(nodes, targetNodeId);
                if (targetNode == null)
                    continue;
                
                var targetType = targetNode["type"]?.GetValue<string>()?.ToLower();
                var targetName = targetNode["name"]?.GetValue<string>();
                
                if (string.IsNullOrEmpty(targetName))
                    continue;
                
                if (targetType == "measure")
                {
                    context.DependentMeasures.Add(targetName);
                }
                else if (targetType == "column" || targetType == "calculatedcolumn")
                {
                    context.DependentColumns.Add(targetName);
                }
            }
            
            context.ImpactRadius = context.DependentMeasures.Count + context.DependentColumns.Count;
        }
        catch (Exception)
        {
            context.IsAvailable = false;
        }
        
        return context;
    }
    
    /// <summary>
    /// Finds a node by name and type.
    /// </summary>
    private JsonNode? FindNode(JsonArray nodes, string name, string type)
    {
        return nodes.FirstOrDefault(n =>
            n?["name"]?.GetValue<string>()?.Equals(name, StringComparison.OrdinalIgnoreCase) == true &&
            n?["type"]?.GetValue<string>()?.Equals(type, StringComparison.OrdinalIgnoreCase) == true);
    }
    
    /// <summary>
    /// Finds a node by ID.
    /// </summary>
    private JsonNode? FindNodeById(JsonArray nodes, string id)
    {
        return nodes.FirstOrDefault(n => n?["id"]?.GetValue<string>() == id);
    }
    
    /// <summary>
    /// Extracts impacted dashboards from lineage metadata.
    /// </summary>
    private List<string> ExtractImpactedDashboards(JsonNode lineageData, string tableNodeId)
    {
        var dashboards = new List<string>();
        
        try
        {
            // Check if lineage includes dashboard/report metadata
            if (lineageData["reports"] is JsonArray reports)
            {
                foreach (var report in reports)
                {
                    var reportName = report?["name"]?.GetValue<string>();
                    var usedTables = report?["usedTables"] as JsonArray;
                    
                    if (!string.IsNullOrEmpty(reportName) && 
                        usedTables?.Any(t => t?.GetValue<string>() == tableNodeId) == true)
                    {
                        dashboards.Add(reportName);
                    }
                }
            }
        }
        catch
        {
            // Silently fail - dashboard metadata is optional
        }
        
        return dashboards;
    }
}

