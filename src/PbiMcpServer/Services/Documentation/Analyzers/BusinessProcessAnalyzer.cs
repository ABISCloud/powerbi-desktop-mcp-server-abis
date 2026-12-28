using System.Linq;
using PbiMcpServer.Models.Documentation.Domain;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Analyzes table names and relationships to detect business process flows
/// </summary>
public class BusinessProcessAnalyzer
{
    private readonly ILogger<BusinessProcessAnalyzer>? _logger;

    public BusinessProcessAnalyzer(ILogger<BusinessProcessAnalyzer>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Detects business process flow from table names and structure
    /// </summary>
    public ProcessFlow DetectProcessFlow(List<TableAnalysis> tables)
    {
        _logger?.LogInformation("Detecting business process flow from {TableCount} tables", tables?.Count ?? 0);
        
        if (tables == null || !tables.Any())
        {
            _logger?.LogWarning("No tables provided - returning default process flow");
            return CreateDefaultProcessFlow();
        }

        // Define GENERIC process keywords - NO DOMAIN-SPECIFIC CONTENT
        var processKeywords = new Dictionary<string, List<string>>
        {
            { "Data", new List<string> { "fact", "dim", "data", "record" } },
            { "Reference", new List<string> { "lookup", "reference", "master", "config" } },
            { "Analysis", new List<string> { "analysis", "report", "summary", "aggregate" } },
            { "Operations", new List<string> { "transaction", "event", "log", "history" } }
        };

        var steps = new List<ProcessStep>();
        var stepOrder = 1;

        // Detect each process step
        _logger?.LogInformation("Analyzing {KeywordGroupCount} process keyword groups", processKeywords.Count);
        
        foreach (var keywordGroup in processKeywords)
        {
            var stepName = keywordGroup.Key;
            var keywords = keywordGroup.Value;
            
            _logger?.LogDebug("Checking step '{StepName}' with keywords: {Keywords}", 
                stepName, string.Join(", ", keywords));
            
            var matchingTables = tables
                .Where(t => keywords.Any(k => t.TableName.Contains(k, StringComparison.OrdinalIgnoreCase)))
                .Select(t => t.TableName)
                .ToList();

            if (matchingTables.Any())
            {
                _logger?.LogInformation("Step '{StepName}' detected with {TableCount} matching tables: {Tables}",
                    stepName, matchingTables.Count, string.Join(", ", matchingTables));
                
                var step = new ProcessStep
                {
                    StepName = stepName,
                    Order = stepOrder++,
                    TableNames = matchingTables,
                    KeyIndicators = keywords.Take(3).ToList(),
                    Description = GenerateStepDescription(stepName, matchingTables)
                };
                
                steps.Add(step);
            }
            else
            {
                _logger?.LogDebug("Step '{StepName}' not detected - no matching tables found", stepName);
            }
        }

        // If no steps detected, try generic detection
        if (!steps.Any())
        {
            _logger?.LogWarning("No specific process steps detected - falling back to generic process flow detection");
            return DetectGenericProcessFlow(tables);
        }

        // Determine process name based on detected steps
        var processName = DetermineProcessName(steps);
        _logger?.LogInformation("Process name determined: '{ProcessName}' with {StepCount} steps", 
            processName, steps.Count);

        var processFlow = new ProcessFlow
        {
            ProcessName = processName,
            Steps = steps.OrderBy(s => s.Order).ToList(),
            Description = GenerateProcessDescription(processName, steps)
        };
        
        _logger?.LogInformation("Business process flow detected: {ProcessName} ({StepSequence})",
            processFlow.ProcessName, string.Join(" → ", processFlow.Steps.Select(s => s.StepName)));
        
        return processFlow;
    }

    private string GenerateStepDescription(string stepName, List<string> tableNames)
    {
        // DYNAMIC descriptions only - no hardcoded domain content
        var tableList = string.Join(", ", tableNames.Select(t => $"`{t}`"));
        return stepName switch
        {
            "Data" => $"Core data tables containing primary business records. Tables: {tableList}",
            "Reference" => $"Reference and lookup tables for master data. Tables: {tableList}",
            "Analysis" => $"Analysis and reporting tables. Tables: {tableList}",
            "Operations" => $"Operational and transactional data. Tables: {tableList}",
            _ => $"{stepName} tables. Tables: {tableList}"
        };
    }

    private string DetermineProcessName(List<ProcessStep> steps)
    {
        // DYNAMIC process name - no hardcoded domain content
        return "Business Process";
    }

    private string GenerateProcessDescription(string processName, List<ProcessStep> steps)
    {
        var stepSequence = string.Join(" → ", steps.Select(s => s.StepName));
        return $"This Power BI model supports {processName} operations through a {stepSequence} workflow. " +
               $"The model provides comprehensive tracking and analytics for each stage of the process.";
    }

    private ProcessFlow CreateDefaultProcessFlow()
    {
        return new ProcessFlow
        {
            ProcessName = "Data Analytics",
            Description = "This Power BI model provides comprehensive data analytics and reporting capabilities.",
            Steps = new List<ProcessStep>
            {
                new ProcessStep
                {
                    StepName = "Data Integration",
                    Order = 1,
                    Description = "Unified view of data from multiple sources"
                },
                new ProcessStep
                {
                    StepName = "Analysis & Reporting",
                    Order = 2,
                    Description = "Real-time insights and decision support"
                }
            }
        };
    }

    private ProcessFlow DetectGenericProcessFlow(List<TableAnalysis> tables)
    {
        // Try to detect process from table name patterns
        var factTables = tables.Where(t => t.Type.Contains("Fact", StringComparison.OrdinalIgnoreCase) || 
                                          t.ColumnCount > 20).ToList();
        var dimensionTables = tables.Where(t => t.Type.Contains("Dimension", StringComparison.OrdinalIgnoreCase) ||
                                               t.ColumnCount < 15).ToList();

        var steps = new List<ProcessStep>();
        
        if (factTables.Any())
        {
            steps.Add(new ProcessStep
            {
                StepName = "Fact Data",
                Order = 1,
                TableNames = factTables.Select(t => t.TableName).ToList(),
                Description = $"Core business data tables: {string.Join(", ", factTables.Take(5).Select(t => $"`{t.TableName}`"))}"
            });
        }

        if (dimensionTables.Any())
        {
            steps.Add(new ProcessStep
            {
                StepName = "Dimension Data",
                Order = 2,
                TableNames = dimensionTables.Select(t => t.TableName).ToList(),
                Description = $"Reference and dimension tables: {string.Join(", ", dimensionTables.Take(5).Select(t => $"`{t.TableName}`"))}"
            });
        }

        return new ProcessFlow
        {
            ProcessName = "Data Analytics",
            Steps = steps,
            Description = "This Power BI model provides data analytics capabilities with fact and dimension tables."
        };
    }
}
