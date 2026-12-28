using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using PbiMcpServer.Services.Documentation;

namespace PbiMcpServer.Infrastructure.ErrorHandling;

public static class ErrorMessageBuilder
{
    public static string BuildComprehensiveErrorMessage(
        string toolName,
        string? methodName,
        TomErrorDetails errorDetails,
        JsonElement? arguments)
    {
        var sb = new StringBuilder();

        sb.AppendLine($"Operation failed: {toolName}");
        if (!string.IsNullOrEmpty(methodName))
            sb.AppendLine($"Capability: {methodName}");

        sb.AppendLine($"\nError: {errorDetails.PrimaryMessage}");

        if (errorDetails.XmlaErrors.Any())
        {
            sb.AppendLine("\nPower BI Validation Errors:");
            foreach (var error in errorDetails.XmlaErrors)
            {
                sb.AppendLine($"  [{error.Code}] {error.Description}");
                if (!string.IsNullOrEmpty(error.Source))
                    sb.AppendLine($"    Location: {error.Source}");
            }
        }

        if (errorDetails.AmoErrors.Any())
        {
            sb.AppendLine("\nAnalysis Services Errors:");
            foreach (var error in errorDetails.AmoErrors)
            {
                sb.AppendLine($"  [{error.Code}] {error.Description}");
                if (!string.IsNullOrEmpty(error.Location))
                    sb.AppendLine($"    Location: {error.Location}");
            }
        }

        if (errorDetails.InnerMessages.Any())
        {
            sb.AppendLine("\nAdditional Details:");
            foreach (var msg in errorDetails.InnerMessages)
                sb.AppendLine($"  - {msg}");
        }

        if (arguments.HasValue && arguments.Value.ValueKind == JsonValueKind.Object)
        {
            var contextParts = new List<string>();

            if (arguments.Value.TryGetProperty("table", out var tableElement))
            {
                var tableName = tableElement.GetString();
                if (!string.IsNullOrEmpty(tableName))
                    contextParts.Add($"Table: {tableName}");
            }

            if (arguments.Value.TryGetProperty("column", out var columnElement))
            {
                var columnName = columnElement.GetString();
                if (!string.IsNullOrEmpty(columnName))
                    contextParts.Add($"Column: {columnName}");
            }
            else if (arguments.Value.TryGetProperty("name", out var nameElement))
            {
                var name = nameElement.GetString();
                if (!string.IsNullOrEmpty(name))
                {
                    if (toolName.Contains("measure"))
                        contextParts.Add($"Measure: {name}");
                    else if (toolName.Contains("column"))
                        contextParts.Add($"Column: {name}");
                    else
                        contextParts.Add($"Name: {name}");
                }
            }

            if (arguments.Value.TryGetProperty("relationshipName", out var relElement))
            {
                var relName = relElement.GetString();
                if (!string.IsNullOrEmpty(relName))
                    contextParts.Add($"Relationship: {relName}");
            }

            if (contextParts.Any())
            {
                sb.AppendLine("\nOperation Context:");
                foreach (var part in contextParts)
                    sb.AppendLine($"  - {part}");
            }
        }

        // Column name collisions and "already exists" errors are self-explanatory — never add ABIS
        // bridge troubleshooting to them, it confuses the agent into thinking there's a connection problem.
        bool isSelfExplainingError =
            errorDetails.PrimaryMessage.Contains("column with the same name", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("already exists", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("Retry with name:", StringComparison.OrdinalIgnoreCase);

        // NOTE: this must only match errors that are actually part of the ABIS-bridge/autodoc workflow the
        // guidance text below describes (workspace slices, graphLineage, "8 analytical phases", etc.).
        // A previous version also matched on `errorDetails.ErrorType == "InvalidOperationException"` and
        // on the message merely containing "Power BI Desktop" -- both are used for all sorts of unrelated,
        // perfectly self-explanatory business-rule errors across the codebase (e.g. "Table 'X' is not a
        // calculated table", a JSON shape mismatch in perspective_add_members), so nearly every unrelated
        // failure was getting this autodoc-specific banner appended. See MCP_LIVE_MODEL_AUDIT.md, finding
        // L1. Only match on content that is actually specific to this workflow.
        bool isWorkflowError = !isSelfExplainingError && (
            errorDetails.PrimaryMessage.Contains("ABIS bridge", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("workspace slice", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("analytical phase", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("troubleshooting guidance", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("workflow troubleshooting", StringComparison.OrdinalIgnoreCase));

        if (isWorkflowError)
        {
            sb.AppendLine("\n");
            sb.AppendLine(AutodocTroubleshooting.BuildTroubleshootingGuidance());
        }

        var suggestions = errorDetails.Suggestions.Any()
            ? errorDetails.Suggestions
            : BuildErrorSuggestions(toolName, errorDetails, arguments);
        if (suggestions.Any())
        {
            sb.AppendLine("\nSuggested Actions:");
            foreach (var suggestion in suggestions)
                sb.AppendLine($"  • {suggestion}");
        }

        if (!string.IsNullOrEmpty(errorDetails.CorrelationId))
        {
            sb.AppendLine($"\nCorrelation ID: {errorDetails.CorrelationId}");
            sb.AppendLine("(Use this ID when reporting issues or checking logs)");
        }

        return sb.ToString().TrimEnd();
    }

    public static List<string> BuildErrorSuggestions(
        string toolName,
        TomErrorDetails errorDetails,
        JsonElement? arguments)
    {
        var suggestions = new List<string>();

        // "Connection" is too generic a substring on its own -- it also appears in unrelated messages like
        // "No connection could be made" for the (separate, self-contained) Crystal Reports sidecar, which
        // has nothing to do with the Power BI Desktop/AS connection these suggestions describe (see
        // MCP_LIVE_MODEL_AUDIT.md, finding L1). Exclude errors that already identify a different subsystem.
        bool mentionsOtherSubsystem = errorDetails.PrimaryMessage.Contains("sidecar", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("Crystal", StringComparison.OrdinalIgnoreCase);

        if (!mentionsOtherSubsystem && (
            errorDetails.PrimaryMessage.Contains("Connection", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("not available", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("not connected", StringComparison.OrdinalIgnoreCase)))
        {
            suggestions.Add("Verify Power BI Desktop is running and has a model open");
            suggestions.Add("Use 'pbi_connect' to check/establish the connection");
            suggestions.Add("Use 'list_ports' to discover available Power BI instances");
        }

        if (errorDetails.PrimaryMessage.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.ErrorType == "NotFound")
        {
            if (errorDetails.PrimaryMessage.Contains("Column", StringComparison.OrdinalIgnoreCase) &&
                errorDetails.PrimaryMessage.Contains("not found", StringComparison.OrdinalIgnoreCase))
            {
                suggestions.Add("Use pbi_read (scope: \"columns\") with the table name to see all columns");
                suggestions.Add("Verify the column name is spelled correctly (case-sensitive)");
            }
            else if (toolName.Contains("table"))
            {
                suggestions.Add("Use pbi_read (scope: \"tables\") to see all available tables");
                suggestions.Add("Verify the table name is spelled correctly (case-sensitive)");
            }
            else if (toolName.Contains("measure"))
            {
                suggestions.Add("Use pbi_read (scope: \"measures\") to see all available measures");
                suggestions.Add("Verify the measure name is spelled correctly (case-sensitive)");
            }
            else if (toolName.Contains("column"))
            {
                suggestions.Add("Use pbi_read (scope: \"columns\") with the table name to see all columns");
                suggestions.Add("Verify the column name is spelled correctly (case-sensitive)");
            }
            else if (toolName.Contains("relationship"))
            {
                suggestions.Add("Use pbi_read (scope: \"relationships\") to see all available relationships");
                suggestions.Add("Verify the relationship name is spelled correctly (case-sensitive)");
            }
        }

        if (errorDetails.XmlaErrors.Any() ||
            errorDetails.PrimaryMessage.Contains("syntax", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("invalid", StringComparison.OrdinalIgnoreCase))
        {
            if (toolName.Contains("measure") || toolName.Contains("dax"))
            {
                suggestions.Add("Check DAX syntax - verify function names, brackets, and operators");
                suggestions.Add("Use 'validate_dax' to validate DAX expressions before creating measures");
                suggestions.Add("Ensure all referenced tables, columns, and measures exist");
            }
            else if (toolName.Contains("powerquery") || toolName.Contains("m_"))
            {
                suggestions.Add("Check Power Query M syntax - verify function names and parameters");
                suggestions.Add("Ensure all referenced tables and columns exist");
            }
        }

        if (errorDetails.PrimaryMessage.Contains("NAME COLLISION", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("retry immediately with name:", StringComparison.OrdinalIgnoreCase))
        {
            suggestions.Add("ACTION REQUIRED: use the suggested name from the error — it is pre-validated and will succeed");
            suggestions.Add("Do NOT retry with the same name — it will fail again for the same reason");
            suggestions.Add("Columns and measures share the same name namespace within a TOM table");
        }
        else if (errorDetails.PrimaryMessage.Contains("already exists", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
        {
            if (toolName.Contains("create"))
            {
                suggestions.Add("Use the corresponding 'update' or 'delete' tool if you want to modify the existing item");
                suggestions.Add("Choose a different name if you want to create a new item");
            }
        }

        if (errorDetails.PrimaryMessage.Contains("permission", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("access", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
        {
            suggestions.Add("Verify you have write permissions to the Power BI model");
            suggestions.Add("Ensure the model is not read-only or protected");
            suggestions.Add("Check if the model file (.pbix/.pbip) is locked by another process");
        }

        if (errorDetails.PrimaryMessage.Contains("timeout", StringComparison.OrdinalIgnoreCase) ||
            errorDetails.PrimaryMessage.Contains("timed out", StringComparison.OrdinalIgnoreCase))
        {
            suggestions.Add("The operation took too long - the model may be large or complex");
            suggestions.Add("Try breaking the operation into smaller steps");
            suggestions.Add("Check if Power BI Desktop is responding (try refreshing the model)");
        }

        if (!suggestions.Any())
        {
            suggestions.Add("Check the detailed error messages above for specific issues");
            suggestions.Add("Verify all required parameters are provided and valid");
            suggestions.Add("Review the operation context to ensure all referenced objects exist");
        }

        return suggestions;
    }
}

