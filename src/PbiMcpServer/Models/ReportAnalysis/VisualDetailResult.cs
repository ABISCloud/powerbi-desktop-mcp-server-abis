using System.Collections.Generic;

namespace PbiMcpServer.Models.ReportAnalysis;

public class VisualDetailResult
{
    public string Report { get; set; } = string.Empty;
    public string Item { get; set; } = string.Empty;
    public string ItemType { get; set; } = string.Empty;
    public List<VisualUsage> Visuals { get; set; } = new();
    public VisualDetailSummary Summary { get; set; } = new();
    public string Note { get; set; } = string.Empty;
}

public class VisualUsage
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Page { get; set; } = string.Empty;
    public string? Title { get; set; }
    
    /// <summary>
    /// How the item is used in this visual:
    /// - entity_binding: Table bound to visual via entity index
    /// - data_binding: Column/measure bound as data field
    /// - values: In the Values well
    /// - category: In Category/Axis
    /// - legend: In Legend
    /// - filter: In visual-level filter
    /// - config: In conditional formatting, target lines, etc.
    /// </summary>
    public string UsageContext { get; set; } = string.Empty;
}

public class VisualDetailSummary
{
    public int TotalVisualsUsing { get; set; }
    public List<string> Pages { get; set; } = new();
}

