using System.Text;

namespace PbiMcpServer.Services.AI;

/// <summary>
/// Centralized prompt templates for AI-controlled autodoc.
/// </summary>
public static class AutodocPrompts
{
    public const string SystemPrompt = "You are an expert Power BI architect. Provide precise, actionable analysis.";

    public static string BuildTableAnalysisPrompt(string serializedSchema)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Analyze the Power BI model schema and produce business descriptions.");
        sb.AppendLine("Schema:");
        sb.AppendLine(serializedSchema);
        sb.AppendLine("Return JSON with tables and columns including businessPurpose and dataQuality notes.");
        return sb.ToString();
    }

    public static string BuildProcessPrompt(string modelSummary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Infer the business process and steps from the model summary.");
        sb.AppendLine(modelSummary);
        sb.AppendLine("Return JSON: { \"processName\": \"...\", \"steps\": [\"...\"], \"rationale\": \"...\" }");
        return sb.ToString();
    }

    public static string BuildDomainPrompt(string modelSummary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Identify the business domain and supporting evidence from model names.");
        sb.AppendLine(modelSummary);
        sb.AppendLine("Return JSON: { \"domain\": \"...\", \"confidence\": 0-1, \"evidence\": [\"...\"] }");
        return sb.ToString();
    }

    public static string BuildRiskPrompt(string modelSummary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Analyze model risks and anti-patterns. Focus on relationships, measures, and DAX.");
        sb.AppendLine(modelSummary);
        sb.AppendLine("Return JSON: { \"risks\": [{\"title\":\"...\",\"impact\":\"...\",\"remediation\":\"...\"}] }");
        return sb.ToString();
    }

    public static string BuildMeasurePrompt(string modelSummary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Propose DAX measures (50+) with rationale. Include table context if needed.");
        sb.AppendLine(modelSummary);
        sb.AppendLine("Return JSON: { \"measures\": [{\"name\":\"...\",\"table\":\"...\",\"expression\":\"...\",\"purpose\":\"...\"}] }");
        return sb.ToString();
    }

    public static string BuildCompliancePrompt(string modelSummary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Map the model to relevant compliance frameworks and highlight gaps.");
        sb.AppendLine(modelSummary);
        sb.AppendLine("Return JSON: { \"frameworks\": [{\"name\":\"...\",\"gaps\":[\"...\"]}] }");
        return sb.ToString();
    }

    public static string BuildDocSummaryPrompt(string executiveSummary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Draft an executive summary for the Power BI model.");
        sb.AppendLine(executiveSummary);
        sb.AppendLine("Return markdown bullet points.");
        return sb.ToString();
    }

    public static string BuildQualityPrompt(string qualitySummary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Provide data quality insights and quick wins.");
        sb.AppendLine(qualitySummary);
        sb.AppendLine("Return JSON: { \"recommendations\": [\"...\"], \"priorities\": [\"...\"] }");
        return sb.ToString();
    }
}
