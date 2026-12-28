using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Services.Documentation.Enrichment;

public sealed class ModelHealthSnapshotBuilder
{
    private readonly int _maxActions;

    public ModelHealthSnapshotBuilder(int maxActions = 10)
    {
        if (maxActions <= 0) throw new ArgumentOutOfRangeException(nameof(maxActions));
        _maxActions = maxActions;
    }

    public ModelHealthSnapshot Build(
        DaxComplexityAnalysisResult? dax,
        DataQualityAnalysisResult? dataQuality,
        TechStackAnalysisResult? techStack)
    {
        var actions = new List<ModelHealthAction>();

        if (dax?.Availability.Status == AnalysisAvailabilityStatus.Available)
        {
            if (dax.Distribution.High > 0)
            {
                actions.Add(new ModelHealthAction
                {
                    Priority = "High",
                    Confidence = "Medium",
                    ImpactType = "Complexity",
                    WhyYouShouldCare = "High DAX complexity increases performance risk and maintenance cost.",
                    Evidence = $"High complexity measures: {dax.Distribution.High} (Comparative)"
                });
            }
        }

        if (dataQuality?.Availability.Status == AnalysisAvailabilityStatus.Available)
        {
            var redFlags = 0;
            if (dataQuality.CheapChecks.TablesWithoutDescription > 0) redFlags++;
            if (dataQuality.CheapChecks.ColumnsWithoutDescription > 0) redFlags++;
            if (dataQuality.CheapChecks.RelationshipTypeMismatches > 0) redFlags++;

            if (redFlags > 0)
            {
                actions.Add(new ModelHealthAction
                {
                    Priority = "Medium",
                    Confidence = "High",
                    ImpactType = "Quality",
                    WhyYouShouldCare = "Metadata gaps and relationship issues make the model harder to govern and troubleshoot.",
                    Evidence = $"Tables without descriptions: {dataQuality.CheapChecks.TablesWithoutDescription}; Columns without descriptions: {dataQuality.CheapChecks.ColumnsWithoutDescription}; Relationship type mismatches: {dataQuality.CheapChecks.RelationshipTypeMismatches}"
                });
            }
        }

        if (techStack?.Availability.Status == AnalysisAvailabilityStatus.Available)
        {
            if (techStack.GatewayRequiredCount > 0)
            {
                actions.Add(new ModelHealthAction
                {
                    Priority = "Medium",
                    Confidence = "High",
                    ImpactType = "Risk",
                    WhyYouShouldCare = "Gateway dependencies add operational complexity and a potential single point of failure.",
                    Evidence = $"Connectors requiring gateway: {techStack.GatewayRequiredCount}"
                });
            }
        }

        var rollup = new ModelHealthRollup
        {
            UnusedObjectsCounts = "NotAvailable",
            ComplexityDistributionCounts = dax?.Availability.Status == AnalysisAvailabilityStatus.Available
                ? $"Low: {dax.Distribution.Low}, Medium: {dax.Distribution.Medium}, High: {dax.Distribution.High} (Comparative)"
                : "NotAvailable",
            DataQualityRedFlagsCounts = dataQuality?.Availability.Status == AnalysisAvailabilityStatus.Available
                ? $"TablesWithoutDescription: {dataQuality.CheapChecks.TablesWithoutDescription}, ColumnsWithoutDescription: {dataQuality.CheapChecks.ColumnsWithoutDescription}, RelationshipTypeMismatches: {dataQuality.CheapChecks.RelationshipTypeMismatches}"
                : "NotAvailable",
            TechStackRiskCategory = techStack?.Availability.Status == AnalysisAvailabilityStatus.Available
                ? techStack.ArchitectureProfile
                : "NotAvailable"
        };

        return new ModelHealthSnapshot
        {
            Availability = AnalysisAvailability.Available(),
            TopActions = actions.Take(_maxActions).ToList(),
            Rollup = rollup
        };
    }
}
