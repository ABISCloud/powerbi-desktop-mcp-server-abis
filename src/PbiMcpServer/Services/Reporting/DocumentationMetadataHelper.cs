using System.Reflection;
using System.Text;

namespace PbiMcpServer.Services.Reporting;

/// <summary>
/// Helper class for generating documentation metadata and billing sections
/// </summary>
public static class DocumentationMetadataHelper
{
    private const string CreatorName = "ABIS Alpha";
    private const string CreatorType = "AI Assistant";
    private const double AbisAlphaSpeedBenefit = 0.30; // 30% discount

    /// <summary>
    /// Gets the ABIS Alpha version from the assembly
    /// </summary>
    public static string GetAbisAlphaVersion()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            var version = assembly.GetName().Version;
            return version != null ? $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}" : "2.0.9.2";
        }
        catch
        {
            return "2.0.9.2"; // Fallback version
        }
    }

    /// <summary>
    /// Estimates manual hours for auto_document_project based on project metrics
    /// </summary>
    public static (double BaseManualHours, double ManualHoursWithAbisAlpha) EstimateDocumentationHours(
        int totalVisuals, int totalTables, int totalRelationships)
    {
        // Base formula from planning document:
        // BaseManualHours = (Visuals * 0.05) + (Tables * 0.25) + (Tables * 0.2) + 0.75
        var baseHours = (totalVisuals * 0.05) + (totalTables * 0.25) + (totalTables * 0.2) + 0.75;
        var withAbisAlpha = baseHours * (1.0 - AbisAlphaSpeedBenefit); // 30% discount
        
        return (baseHours, withAbisAlpha);
    }

    /// <summary>
    /// Estimates time saved by adding descriptions and synonyms for each table
    /// </summary>
    /// <param name="totalTables">Total number of tables in the model</param>
    /// <returns>Tuple of (BaseHours, HoursWithAbisAlpha) for description/synonym work</returns>
    public static (double BaseHours, double HoursWithAbisAlpha) EstimateDescriptionTime(int totalTables)
    {
        // Time estimates per table:
        // - Adding description: ~0.1 hours (6 minutes) - includes analysis, writing, review
        // - Adding synonyms: ~0.05 hours (3 minutes) - includes research, validation
        // Total per table: ~0.15 hours
        const double hoursPerTable = 0.15;
        
        var baseHours = totalTables * hoursPerTable;
        var withAbisAlpha = baseHours * (1.0 - AbisAlphaSpeedBenefit); // 30% discount
        
        return (baseHours, withAbisAlpha);
    }

    /// <summary>
    /// Estimates tokens used for generating descriptions and synonyms
    /// </summary>
    /// <param name="totalTables">Total number of tables</param>
    /// <param name="avgDescriptionLength">Average description length in characters (default: 200)</param>
    /// <param name="avgSynonymsPerTable">Average number of synonyms per table (default: 3)</param>
    /// <returns>Tuple of (InputTokens, OutputTokens, TotalTokens)</returns>
    public static (int InputTokens, int OutputTokens, int TotalTokens) EstimateDescriptionTokens(
        int totalTables, int avgDescriptionLength = 200, int avgSynonymsPerTable = 3)
    {
        // Input tokens: table metadata, context, ABIS analysis
        // Estimated: ~500 tokens per table for input (table name, columns, context)
        var inputTokensPerTable = 500;
        var totalInputTokens = totalTables * inputTokensPerTable;
        
        // Output tokens: description + synonyms
        // Description: ~avgDescriptionLength characters
        // Synonyms: ~avgSynonymsPerTable * 20 characters per synonym
        var outputCharsPerTable = avgDescriptionLength + (avgSynonymsPerTable * 20);
        var totalOutputChars = totalTables * outputCharsPerTable;
        
        // Convert to tokens using standard formula
        const double charsPerToken = 4.0;
        const double overhead = 1.15;
        var totalOutputTokens = (int)Math.Ceiling((totalOutputChars / charsPerToken) * overhead);
        
        var totalTokens = totalInputTokens + totalOutputTokens;
        
        return (totalInputTokens, totalOutputTokens, totalTokens);
    }

    /// <summary>
    /// Estimates token usage based on content size (fallback when actual tokens not provided)
    /// </summary>
    public static (int InputTokens, int OutputTokens, int TotalTokens) EstimateTokens(
        int inputCharacterCount, int outputCharacterCount)
    {
        // Formula: EstimatedTokens = (CharacterCount / 4) * 1.15
        const double charsPerToken = 4.0;
        const double overhead = 1.15;
        
        var inputTokens = (int)Math.Ceiling((inputCharacterCount / charsPerToken) * overhead);
        var outputTokens = (int)Math.Ceiling((outputCharacterCount / charsPerToken) * overhead);
        var totalTokens = inputTokens + outputTokens;
        
        return (inputTokens, outputTokens, totalTokens);
    }

    /// <summary>
    /// Generates HTML for documentation metadata section
    /// </summary>
    public static string GenerateMetadataHtml(
        DateTime generatedAt,
        int? inputTokens = null,
        int? outputTokens = null,
        int? totalTokens = null,
        double? baseManualHours = null,
        double? manualHoursWithAbisAlpha = null,
        double? actualGenerationSeconds = null,
        string? projectName = null,
        string? clientName = null,
        double? descriptionTimeSaved = null,
        int? descriptionTokens = null)
    {
        var sb = new StringBuilder();
        var version = GetAbisAlphaVersion();
        var utcTime = generatedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
        
        // Calculate efficiency metrics if we have the data
        double? efficiencyRatio = null;
        double? timeSavedHours = null;
        
        if (baseManualHours.HasValue && actualGenerationSeconds.HasValue)
        {
            var actualHours = actualGenerationSeconds.Value / 3600.0;
            if (manualHoursWithAbisAlpha.HasValue && actualHours > 0)
            {
                efficiencyRatio = manualHoursWithAbisAlpha.Value / actualHours;
            }
            timeSavedHours = baseManualHours.Value - actualHours;
        }

        sb.AppendLine("        <section class=\"doc-metadata-section\">");
        sb.AppendLine("            <div class=\"metadata-header\" onclick=\"toggleMetadata()\">");
        sb.AppendLine("                <h3>📋 Documentation Metadata</h3>");
        sb.AppendLine("                <span class=\"toggle-icon\" id=\"metadataToggle\">▼</span>");
        sb.AppendLine("            </div>");
        sb.AppendLine("            <div class=\"metadata-content\" id=\"metadataContent\" style=\"display: none;\">");
        sb.AppendLine("                <div class=\"metadata-grid\">");
        
        // Creator Information
        sb.AppendLine("                    <div class=\"metadata-item\">");
        sb.AppendLine($"                        <span class=\"metadata-label\">Creator:</span>");
        sb.AppendLine($"                        <span class=\"metadata-value\">{EscapeHtml(CreatorName)} v{version} ({CreatorType})</span>");
        sb.AppendLine("                    </div>");
        
        // Generation Timestamp
        sb.AppendLine("                    <div class=\"metadata-item\">");
        sb.AppendLine("                        <span class=\"metadata-label\">Generated:</span>");
        sb.AppendLine($"                        <span class=\"metadata-value\">{utcTime} (UTC)</span>");
        sb.AppendLine("                    </div>");
        
        // Token Usage
        if (totalTokens.HasValue || inputTokens.HasValue || outputTokens.HasValue)
        {
            sb.AppendLine("                    <div class=\"metadata-item\">");
            sb.AppendLine("                        <span class=\"metadata-label\">Tokens Used:</span>");
            if (totalTokens.HasValue && inputTokens.HasValue && outputTokens.HasValue)
            {
                sb.AppendLine($"                        <span class=\"metadata-value\">{totalTokens:N0} total ({inputTokens:N0} input + {outputTokens:N0} output)</span>");
            }
            else if (totalTokens.HasValue)
            {
                sb.AppendLine($"                        <span class=\"metadata-value\">{totalTokens:N0} total</span>");
            }
            else
            {
                sb.AppendLine("                        <span class=\"metadata-value\">Estimated</span>");
            }
            sb.AppendLine("                    </div>");
        }
        
        // Manual Effort Comparison
        if (baseManualHours.HasValue)
        {
            sb.AppendLine("                    <div class=\"metadata-item\">");
            sb.AppendLine("                        <span class=\"metadata-label\">Base Manual Effort:</span>");
            sb.AppendLine($"                        <span class=\"metadata-value\">{baseManualHours.Value:F2} hours (without ABIS Alpha)</span>");
            sb.AppendLine("                    </div>");
            
            if (manualHoursWithAbisAlpha.HasValue)
            {
                sb.AppendLine("                    <div class=\"metadata-item\">");
                sb.AppendLine("                        <span class=\"metadata-label\">Manual with ABIS Alpha:</span>");
                sb.AppendLine($"                        <span class=\"metadata-value\">{manualHoursWithAbisAlpha.Value:F2} hours ({AbisAlphaSpeedBenefit * 100:F0}% faster)</span>");
                sb.AppendLine("                    </div>");
            }
        }
        
        // Actual Generation Time
        if (actualGenerationSeconds.HasValue)
        {
            var seconds = actualGenerationSeconds.Value;
            var timeDisplay = seconds < 60 
                ? $"{seconds:F1} seconds"
                : seconds < 3600 
                    ? $"{seconds / 60:F1} minutes"
                    : $"{seconds / 3600:F2} hours";
            
            sb.AppendLine("                    <div class=\"metadata-item\">");
            sb.AppendLine("                        <span class=\"metadata-label\">Automated Generation:</span>");
            sb.AppendLine($"                        <span class=\"metadata-value\">{timeDisplay}</span>");
            sb.AppendLine("                    </div>");
        }
        
        // Efficiency Ratio
        if (efficiencyRatio.HasValue)
        {
            sb.AppendLine("                    <div class=\"metadata-item\">");
            sb.AppendLine("                        <span class=\"metadata-label\">Efficiency vs Manual:</span>");
            sb.AppendLine($"                        <span class=\"metadata-value\">~{efficiencyRatio.Value:F0}x faster than manual with ABIS Alpha</span>");
            sb.AppendLine("                    </div>");
        }
        
        // Time Saved
        if (timeSavedHours.HasValue)
        {
            sb.AppendLine("                    <div class=\"metadata-item\">");
            sb.AppendLine("                        <span class=\"metadata-label\">Time Saved:</span>");
            sb.AppendLine($"                        <span class=\"metadata-value\">~{timeSavedHours.Value:F2} hours (vs base manual)</span>");
            sb.AppendLine("                    </div>");
        }
        
        // Description Time Saved
        if (descriptionTimeSaved.HasValue)
        {
            sb.AppendLine("                    <div class=\"metadata-item\">");
            sb.AppendLine("                        <span class=\"metadata-label\">Description Time Saved:</span>");
            sb.AppendLine($"                        <span class=\"metadata-value\">~{descriptionTimeSaved.Value:F2} hours (descriptions + synonyms per table)</span>");
            sb.AppendLine("                    </div>");
        }
        
        // Description Tokens
        if (descriptionTokens.HasValue)
        {
            sb.AppendLine("                    <div class=\"metadata-item\">");
            sb.AppendLine("                        <span class=\"metadata-label\">Description Tokens:</span>");
            sb.AppendLine($"                        <span class=\"metadata-value\">~{descriptionTokens.Value:N0} tokens (for table descriptions + synonyms)</span>");
            sb.AppendLine("                    </div>");
        }
        
        // ABIS Alpha Benefit
        sb.AppendLine("                    <div class=\"metadata-item\">");
        sb.AppendLine("                        <span class=\"metadata-label\">ABIS Alpha Benefit:</span>");
        sb.AppendLine($"                        <span class=\"metadata-value\">{AbisAlphaSpeedBenefit * 100:F0}% speed improvement on manual work</span>");
        sb.AppendLine("                    </div>");
        
        // Project Context (if available)
        if (!string.IsNullOrWhiteSpace(projectName) || !string.IsNullOrWhiteSpace(clientName))
        {
            sb.AppendLine("                    <div class=\"metadata-item\">");
            sb.AppendLine("                        <span class=\"metadata-label\">Project Context:</span>");
            var contextParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(projectName)) contextParts.Add($"Project: {EscapeHtml(projectName)}");
            if (!string.IsNullOrWhiteSpace(clientName)) contextParts.Add($"Client: {EscapeHtml(clientName)}");
            sb.AppendLine($"                        <span class=\"metadata-value\">{string.Join(", ", contextParts)}</span>");
            sb.AppendLine("                    </div>");
        }
        
        sb.AppendLine("                </div>");
        sb.AppendLine("            </div>");
        sb.AppendLine("        </section>");
        
        return sb.ToString();
    }

    /// <summary>
    /// Generates HTML for billing/accounting selection section
    /// </summary>
    public static string GenerateBillingSectionHtml()
    {
        var sb = new StringBuilder();
        
        sb.AppendLine("        <section class=\"billing-section\">");
        sb.AppendLine("            <h3>💳 Billing/Accounting Selection (Abrechnung)</h3>");
        sb.AppendLine("            <p class=\"billing-instruction\">Please select your preferred billing method:</p>");
        sb.AppendLine("            <div class=\"billing-options\">");
        
        // Fixed Price
        sb.AppendLine("                <label class=\"billing-option\">");
        sb.AppendLine("                    <input type=\"checkbox\" name=\"billing\" value=\"fixed-price\">");
        sb.AppendLine("                    <span class=\"checkmark\"></span>");
        sb.AppendLine("                    <div class=\"option-content\">");
        sb.AppendLine("                        <span class=\"option-label\">Fixed Price (Festpreis)</span>");
        sb.AppendLine("                        <span class=\"option-description\">Single fixed price for the entire project</span>");
        sb.AppendLine("                    </div>");
        sb.AppendLine("                </label>");
        
        // Time and Materials
        sb.AppendLine("                <label class=\"billing-option\">");
        sb.AppendLine("                    <input type=\"checkbox\" name=\"billing\" value=\"time-materials\">");
        sb.AppendLine("                    <span class=\"checkmark\"></span>");
        sb.AppendLine("                    <div class=\"option-content\">");
        sb.AppendLine("                        <span class=\"option-label\">Time and Materials (Zeit und Material)</span>");
        sb.AppendLine("                        <span class=\"option-description\">Billing based on actual hours worked</span>");
        sb.AppendLine("                    </div>");
        sb.AppendLine("                </label>");
        
        // Per Project
        sb.AppendLine("                <label class=\"billing-option\">");
        sb.AppendLine("                    <input type=\"checkbox\" name=\"billing\" value=\"per-project\">");
        sb.AppendLine("                    <span class=\"checkmark\"></span>");
        sb.AppendLine("                    <div class=\"option-content\">");
        sb.AppendLine("                        <span class=\"option-label\">Per Project (Pro Projekt)</span>");
        sb.AppendLine("                        <span class=\"option-description\">Billing per project milestone/deliverable</span>");
        sb.AppendLine("                    </div>");
        sb.AppendLine("                </label>");
        
        // Per Hour
        sb.AppendLine("                <label class=\"billing-option\">");
        sb.AppendLine("                    <input type=\"checkbox\" name=\"billing\" value=\"per-hour\">");
        sb.AppendLine("                    <span class=\"checkmark\"></span>");
        sb.AppendLine("                    <div class=\"option-content\">");
        sb.AppendLine("                        <span class=\"option-label\">Per Hour (Pro Stunde)</span>");
        sb.AppendLine("                        <span class=\"option-description\">Hourly billing rate</span>");
        sb.AppendLine("                    </div>");
        sb.AppendLine("                </label>");
        
        // Subscription
        sb.AppendLine("                <label class=\"billing-option\">");
        sb.AppendLine("                    <input type=\"checkbox\" name=\"billing\" value=\"subscription\">");
        sb.AppendLine("                    <span class=\"checkmark\"></span>");
        sb.AppendLine("                    <div class=\"option-content\">");
        sb.AppendLine("                        <span class=\"option-label\">Subscription (Abonnement)</span>");
        sb.AppendLine("                        <span class=\"option-description\">Monthly/annual subscription model</span>");
        sb.AppendLine("                    </div>");
        sb.AppendLine("                </label>");
        
        // Hybrid Model
        sb.AppendLine("                <label class=\"billing-option\">");
        sb.AppendLine("                    <input type=\"checkbox\" name=\"billing\" value=\"hybrid\">");
        sb.AppendLine("                    <span class=\"checkmark\"></span>");
        sb.AppendLine("                    <div class=\"option-content\">");
        sb.AppendLine("                        <span class=\"option-label\">Hybrid Model (Hybrides Modell)</span>");
        sb.AppendLine("                        <span class=\"option-description\">Combination of fixed price + time and materials</span>");
        sb.AppendLine("                    </div>");
        sb.AppendLine("                </label>");
        
        sb.AppendLine("            </div>");
        sb.AppendLine("            <div class=\"billing-note\">");
        sb.AppendLine("                <p><strong>Note:</strong> Please check your preferred billing option. This selection will be used for project billing and accounting purposes.</p>");
        sb.AppendLine("            </div>");
        sb.AppendLine("        </section>");
        
        return sb.ToString();
    }

    /// <summary>
    /// Generates CSS styles for metadata and billing sections
    /// </summary>
    public static string GenerateMetadataStyles()
    {
        return @"        <style>
        .doc-metadata-section {
            margin: 30px 0;
            background: #f8f9fa;
            border: 1px solid #e0e0e0;
            border-radius: 8px;
            overflow: hidden;
        }
        .metadata-header {
            background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
            color: white;
            padding: 15px 20px;
            cursor: pointer;
            display: flex;
            justify-content: space-between;
            align-items: center;
            transition: background 0.3s;
        }
        .metadata-header:hover {
            background: linear-gradient(135deg, #764ba2 0%, #667eea 100%);
        }
        .metadata-header h3 {
            margin: 0;
            font-size: 1.2em;
        }
        .toggle-icon {
            font-size: 1.2em;
            transition: transform 0.3s;
        }
        .toggle-icon.rotated {
            transform: rotate(180deg);
        }
        .metadata-content {
            padding: 20px;
        }
        .metadata-grid {
            display: grid;
            grid-template-columns: repeat(auto-fit, minmax(300px, 1fr));
            gap: 15px;
        }
        .metadata-item {
            display: flex;
            flex-direction: column;
            gap: 5px;
        }
        .metadata-label {
            font-weight: 600;
            color: #667eea;
            font-size: 0.9em;
            text-transform: uppercase;
        }
        .metadata-value {
            color: #333;
            font-size: 1em;
            font-family: 'Courier New', monospace;
        }
        .billing-section {
            margin-top: 40px;
            padding: 30px;
            background: white;
            border: 2px solid #e0e0e0;
            border-radius: 8px;
            page-break-inside: avoid;
        }
        .billing-section h3 {
            color: #667eea;
            font-size: 1.5em;
            margin-bottom: 15px;
            padding-bottom: 10px;
            border-bottom: 2px solid #667eea;
        }
        .billing-instruction {
            color: #555;
            margin-bottom: 20px;
            font-size: 1.1em;
        }
        .billing-options {
            display: flex;
            flex-direction: column;
            gap: 15px;
        }
        .billing-option {
            display: flex;
            align-items: flex-start;
            padding: 15px;
            background: #f8f9fa;
            border: 1px solid #e0e0e0;
            border-radius: 6px;
            cursor: pointer;
            transition: all 0.3s;
        }
        .billing-option:hover {
            background: #e8eaf6;
            border-color: #667eea;
        }
        .billing-option input[type=""checkbox""] {
            width: 20px;
            height: 20px;
            margin-right: 15px;
            margin-top: 2px;
            cursor: pointer;
            flex-shrink: 0;
        }
        .option-content {
            flex: 1;
            display: flex;
            flex-direction: column;
            gap: 5px;
        }
        .option-label {
            font-weight: bold;
            color: #333;
            font-size: 1.1em;
        }
        .option-description {
            color: #666;
            font-size: 0.9em;
        }
        .billing-note {
            margin-top: 20px;
            padding: 15px;
            background: #fff3cd;
            border-left: 4px solid #ffc107;
            border-radius: 4px;
        }
        .billing-note p {
            margin: 0;
            color: #856404;
        }
        @media print {
            .doc-metadata-section {
                border: 1px solid #000;
            }
            .metadata-content {
                display: block !important;
            }
            .metadata-header {
                cursor: default;
            }
            .billing-section {
                border: 1px solid #000;
            }
            .billing-option {
                page-break-inside: avoid;
            }
            .billing-option input[type=""checkbox""] {
                -webkit-appearance: checkbox;
                appearance: checkbox;
            }
        }
        </style>
        <script>
        function toggleMetadata() {
            const content = document.getElementById('metadataContent');
            const toggle = document.getElementById('metadataToggle');
            if (content.style.display === 'none') {
                content.style.display = 'block';
                toggle.classList.add('rotated');
            } else {
                content.style.display = 'none';
                toggle.classList.remove('rotated');
            }
        }
        </script>";
    }

    private static string EscapeHtml(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        
        return text
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&#39;");
    }
}

