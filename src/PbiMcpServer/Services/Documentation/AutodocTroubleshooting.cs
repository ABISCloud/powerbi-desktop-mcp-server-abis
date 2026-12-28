namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Troubleshooting guidance for autodoc
/// Extracted from AutodocWorkflowDefinition.cs
/// </summary>
public static class AutodocTroubleshooting
{
    /// <summary>
    /// Builds troubleshooting guidance text
    /// </summary>
    public static string BuildTroubleshootingGuidance()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════════════════════════════════════════════════");
        sb.AppendLine("⚠️ TROUBLESHOOTING GUIDANCE ⚠️");
        sb.AppendLine("═══════════════════════════════════════════════════════════════════════════════════════");
        sb.AppendLine();
        sb.AppendLine("The system ALREADY ATTEMPTED the following automatically:");
        sb.AppendLine("  • Checked ABIS bridge health via HTTP");
        sb.AppendLine("  • Retrieved workspace slice via bridge");
        sb.AppendLine("  • Retrieved graphLineage slice via bridge");
        sb.AppendLine("  • Attempted to execute 8 analytical phases");
        sb.AppendLine();
        sb.AppendLine("This failed. Use these DIAGNOSTIC CHECKS to troubleshoot:");
        sb.AppendLine();
        sb.AppendLine("1. Verify Power BI Desktop is running with a model open");
        sb.AppendLine("2. Verify ABIS Desktop MCP is running (check http://127.0.0.1:8765/mcp/health)");
        sb.AppendLine("3. Check that workspace slice is available");
        sb.AppendLine("4. Review error messages above for specific failure points");
        sb.AppendLine();
        sb.AppendLine("═══════════════════════════════════════════════════════════════════════════════════════");
        
        return sb.ToString();
    }
}
