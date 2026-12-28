using System;
using System.Collections.Generic;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Domain;

public static class DomainFrameworks
{
    public static readonly DomainFramework EnergyUtilities = new()
    {
        DomainId = "energy_utilities",
        DisplayName = "Energy/Utilities",
        ComplianceFrameworks = new List<ComplianceFrameworkDef>
        {
            new("ISO 9001:2015", "Quality Management", "High"),
            new("IEC 61850", "Power System Communication", "Medium"),
            new("IEC 62196", "EV Charging Standards", "Medium")
        },
        RecommendedMeasures = new List<MeasureTemplate>
        {
            new("Total Charging Stations", "COUNTA(fact_*[StationId])", "critical", "Network size tracking"),
            new("Stations by Status", "DISTINCTCOUNT(...)", "critical", "Deployment tracking"),
            new("Commissioned Stations (YTD)", "CALCULATE(COUNTA(...), YEAR-TO-DATE)", "critical", "Growth metrics"),
            new("Stations by Business Model", "DISTINCTCOUNT(...) by Geschäftsmodell", "high", "Mix by business model"),
            new("Stations by Charging Type", "DISTINCTCOUNT(...) by Ladeart", "high", "AC/DC/HPC distribution")
        },
        Governance = new GovernanceConfig
        {
            Owner = "Network Operations",
            RefreshRecommended = "Daily",
            ServiceLevelAgreement = "99.5% availability",
            RlsRecommended = true,
            RlsBy = new List<string> { "Standort region" }
        },
        DataQualityChecks = new List<string>
        {
            "Check for null values in location hierarchy",
            "Validate referential integrity across Standort tables",
            "Monitor for duplicate station records"
        }
    };

    public static readonly DomainFramework PharmaceuticalQc = new()
    {
        DomainId = "pharma_qc",
        DisplayName = "Pharmaceutical QC",
        ComplianceFrameworks = new List<ComplianceFrameworkDef>
        {
            new("21 CFR Part 11", "Electronic Records and Signatures", "Critical"),
            new("GMP Annex 11", "Computerized Systems", "Critical"),
            new("ALCOA+", "Data Integrity Principles", "Critical")
        },
        RecommendedMeasures = new List<MeasureTemplate>
        {
            new("Pass Rate", "CALCULATE(COUNT(TestResult), TestResult='PASS') / COUNTA(TestResult)", "critical", "Yield of QC tests"),
            new("Failing Lots", "DISTINCTCOUNT(LotId) where Status='FAILED'", "critical", "Identify nonconforming lots"),
            new("Contamination Incidents", "COUNTIF(TAMC > Limit or TYMC > Limit)", "critical", "Monitor microbial contamination")
        },
        Governance = new GovernanceConfig
        {
            Owner = "Quality Assurance",
            RefreshRecommended = "Daily",
            ServiceLevelAgreement = "99.9% auditability",
            RlsRecommended = true,
            RlsBy = new List<string> { "Site", "Product" }
        }
    };

    public static readonly DomainFramework Manufacturing = new()
    {
        DomainId = "manufacturing",
        DisplayName = "Manufacturing",
        ComplianceFrameworks = new List<ComplianceFrameworkDef>
        {
            new("ISO 9001:2015", "Quality Management", "High"),
            new("ISO 55000", "Asset Management", "Medium")
        },
        RecommendedMeasures = new List<MeasureTemplate>
        {
            new("Overall Equipment Effectiveness", "((Availability*Performance*Quality))", "critical", "OEE baseline"),
            new("Throughput", "SUM(FactProduction[Units])", "high", "Production throughput"),
            new("Scrap Rate", "SUM(FactProduction[Scrap]) / SUM(FactProduction[Units])", "high", "Quality loss")
        },
        Governance = new GovernanceConfig
        {
            Owner = "Manufacturing Ops",
            RefreshRecommended = "Hourly",
            ServiceLevelAgreement = "99.5% availability",
            RlsRecommended = true,
            RlsBy = new List<string> { "Plant", "Line" }
        }
    };

    public static readonly DomainFramework Finance = new()
    {
        DomainId = "finance",
        DisplayName = "Finance",
        ComplianceFrameworks = new List<ComplianceFrameworkDef>
        {
            new("SOX", "Financial Controls", "Critical"),
            new("IFRS", "Financial Reporting", "High")
        },
        RecommendedMeasures = new List<MeasureTemplate>
        {
            new("Gross Margin", "SUM(Revenue) - SUM(COGS)", "critical", "Profitability"),
            new("Operating Expense Ratio", "SUM(Opex) / SUM(Revenue)", "high", "Cost efficiency"),
            new("Variance to Budget", "SUM(Actual) - SUM(Budget)", "high", "Budget adherence")
        },
        Governance = new GovernanceConfig
        {
            Owner = "Controlling",
            RefreshRecommended = "Daily",
            ServiceLevelAgreement = "99.9% accuracy",
            RlsRecommended = true,
            RlsBy = new List<string> { "LegalEntity", "CostCenter" }
        }
    };

    public static readonly DomainFramework Generic = new()
    {
        DomainId = "generic",
        DisplayName = "Generic",
        ComplianceFrameworks = new List<ComplianceFrameworkDef>(),
        RecommendedMeasures = new List<MeasureTemplate>(),
        Governance = new GovernanceConfig
        {
            Owner = "Data Team",
            RefreshRecommended = "Daily",
            ServiceLevelAgreement = "Standard",
            RlsRecommended = false
        },
        Documentation = new DocumentationConfig
        {
            Stakeholders = new List<StakeholderTemplate>
            {
                new StakeholderTemplate
                {
                    Role = "Business Analyst",
                    WhatTheyMonitor = "Data quality, KPIs, and business metrics",
                    ModelSupport = "Model provides data aggregation and basic analysis",
                    DecisionPerspective = "Operational insights and reporting"
                },
                new StakeholderTemplate
                {
                    Role = "Data Engineer",
                    WhatTheyMonitor = "Data pipelines, refresh schedules, and data integration",
                    ModelSupport = "Model supports automated data transformation and integration",
                    DecisionPerspective = "Technical reliability and data flow"
                },
                new StakeholderTemplate
                {
                    Role = "Executive Leadership",
                    WhatTheyMonitor = "Strategic KPIs and high-level trends",
                    ModelSupport = "Model delivers summarized metrics and visualizations",
                    DecisionPerspective = "Strategic decision-making"
                }
            }
        }
    };

    public static DomainFramework GetByDomainId(string domainId)
    {
        var key = domainId?.ToLowerInvariant() ?? "generic";

        var framework = key switch
        {
            "energy_utilities" => EnergyUtilities,
            "pharma_qc" => PharmaceuticalQc,
            "manufacturing" => Manufacturing,
            "finance" => Finance,
            _ => Generic
        };

        var docConfig = DomainDocumentationLoader.LoadConfiguration();
        if (docConfig.Domains.TryGetValue(key, out var domainDoc))
        {
            framework.Documentation = domainDoc;
        }
        // If domain not found in JSON, keep the default Documentation already set on the framework

        return framework;
    }
}

public class DomainFramework
{
    public string DomainId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public IList<ComplianceFrameworkDef> ComplianceFrameworks { get; set; } = new List<ComplianceFrameworkDef>();
    public IList<MeasureTemplate> RecommendedMeasures { get; set; } = new List<MeasureTemplate>();
    public GovernanceConfig Governance { get; set; } = new GovernanceConfig();
    public IList<string> DataQualityChecks { get; set; } = new List<string>();
    public DocumentationConfig Documentation { get; set; } = new DocumentationConfig();
}

public record ComplianceFrameworkDef(string Name, string Type, string Priority)
{
    public IList<string> GapsToCheck { get; init; } = new List<string>();
}

public record MeasureTemplate(string Name, string Formula, string Criticality, string Purpose);

public class GovernanceConfig
{
    public string Owner { get; set; } = string.Empty;
    public string RefreshRecommended { get; set; } = string.Empty;
    public string ServiceLevelAgreement { get; set; } = string.Empty;
    public bool RlsRecommended { get; set; }
    public IList<string> RlsBy { get; set; } = new List<string>();
}

public class DocumentationConfig
{
    public IList<StakeholderTemplate> Stakeholders { get; set; } = new List<StakeholderTemplate>();
    public IList<ProcessStepDecisionRole> ProcessStepRoles { get; set; } = new List<ProcessStepDecisionRole>();
    public IDictionary<string, string> ComplianceGlossary { get; set; } = new Dictionary<string, string>();
    public ReportThresholds ReportThresholds { get; set; } = new ReportThresholds();
}

public class StakeholderTemplate
{
    public string Role { get; set; } = string.Empty;
    public string WhatTheyMonitor { get; set; } = string.Empty;
    public string ModelSupport { get; set; } = string.Empty;
    public string DecisionPerspective { get; set; } = string.Empty;
}

public class ProcessStepDecisionRole
{
    public string ProcessStepPattern { get; set; } = string.Empty;
    public string DecisionRole { get; set; } = string.Empty;
}

public class ReportThresholds
{
    public int PageCountHigh { get; set; } = 12;
    public int VisualCountHigh { get; set; } = 60;
    public int VisualCountMedium { get; set; } = 30;
}
