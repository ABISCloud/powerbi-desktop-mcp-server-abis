using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Metadata;

/// <summary>
/// Lineage context extracted from ABIS graph lineage slice showing downstream
/// dependencies and impact radius for an entity.
/// </summary>
public class LineageContext
{
    /// <summary>
    /// List of measures that depend on this entity.
    /// </summary>
    public List<string> DependentMeasures { get; set; } = new();
    
    /// <summary>
    /// List of calculated columns that depend on this entity.
    /// </summary>
    public List<string> DependentColumns { get; set; } = new();
    
    /// <summary>
    /// List of calculated tables that depend on this entity.
    /// </summary>
    public List<string> DependentTables { get; set; } = new();
    
    /// <summary>
    /// Impact radius: total number of entities affected by changes to this entity.
    /// </summary>
    public int ImpactRadius { get; set; }
    
    /// <summary>
    /// List of dashboards or key reports impacted by this entity.
    /// </summary>
    public List<string> ImpactedDashboards { get; set; } = new();
    
    /// <summary>
    /// Whether lineage information is available from ABIS.
    /// </summary>
    public bool IsAvailable { get; set; }
    
    /// <summary>
    /// Whether this entity has downstream dependencies.
    /// </summary>
    public bool HasDependencies => DependentMeasures.Count > 0 || 
                                    DependentColumns.Count > 0 || 
                                    DependentTables.Count > 0;
}

