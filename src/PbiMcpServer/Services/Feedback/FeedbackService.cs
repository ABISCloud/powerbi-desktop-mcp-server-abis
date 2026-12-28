using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PbiMcpServer.Services.Telemetry;

namespace PbiMcpServer.Services.Feedback;

/// <summary>
/// Service for generating feedback links and processing feedback responses.
/// </summary>
public class FeedbackService
{
    private readonly TelemetryService _telemetry;
    private readonly string _feedbackDirectory;
    
    public FeedbackService(TelemetryService telemetry, string? basePath = null)
    {
        _telemetry = telemetry;
        
        var appData = basePath ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _feedbackDirectory = Path.Combine(appData, "PbiMcpServer", "feedback");
        Directory.CreateDirectory(_feedbackDirectory);
    }
    
    /// <summary>
    /// Generates a feedback context ID for tracking.
    /// </summary>
    public string GenerateFeedbackId()
    {
        // Generate a short, unique ID
        var bytes = RandomNumberGenerator.GetBytes(6);
        return Convert.ToBase64String(bytes)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');
    }
    
    /// <summary>
    /// Generates markdown footer with feedback options.
    /// </summary>
    public string GenerateFeedbackMarkdown(string feedbackId, GapAnalysisContext context)
    {
        // Store context for later correlation
        StoreContext(feedbackId, context);
        
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine("### 📊 War diese Gap-Analyse hilfreich?");
        sb.AppendLine();
        sb.AppendLine("Ihr Feedback hilft uns, diese Funktion zu verbessern.");
        sb.AppendLine();
        sb.AppendLine("| Bewertung | Link |");
        sb.AppendLine("|-----------|------|");
        sb.AppendLine($"| 👍 Sehr hilfreich | `feedback:{feedbackId}:helpful:yes` |");
        sb.AppendLine($"| 👎 Nicht hilfreich | `feedback:{feedbackId}:helpful:no` |");
        sb.AppendLine($"| ✅ Ich habe Beschreibungen hinzugefügt | `feedback:{feedbackId}:action:added` |");
        sb.AppendLine($"| 📅 Ich plane, Beschreibungen hinzuzufügen | `feedback:{feedbackId}:action:planned` |");
        sb.AppendLine();
        sb.AppendLine("> **Tipp:** Kopieren Sie den Feedback-Code und senden Sie ihn als Nachricht,");
        sb.AppendLine("> oder nutzen Sie das `submit_gap_analysis_feedback` Tool.");
        sb.AppendLine();
        sb.AppendLine($"*Feedback-ID: `{feedbackId}`*");
        
        return sb.ToString();
    }
    
    /// <summary>
    /// Processes feedback from user input.
    /// Returns true if feedback was valid and processed.
    /// </summary>
    public async Task<FeedbackResult> ProcessFeedbackAsync(string input)
    {
        // Parse feedback code: feedback:{id}:{type}:{value}
        if (!input.StartsWith("feedback:", StringComparison.OrdinalIgnoreCase))
        {
            return FeedbackResult.Invalid("Ungültiges Feedback-Format");
        }
        
        var parts = input.Split(':');
        if (parts.Length < 4)
        {
            return FeedbackResult.Invalid("Unvollständiges Feedback-Format");
        }
        
        var feedbackId = parts[1];
        var feedbackType = parts[2];
        var feedbackValue = parts[3];
        
        // Load context
        var context = LoadContext(feedbackId);
        if (context == null)
        {
            return FeedbackResult.Invalid($"Feedback-ID '{feedbackId}' nicht gefunden oder abgelaufen");
        }
        
        // Create feedback event
        var evt = new UserFeedbackEvent
        {
            FeedbackSource = "markdown_link"
        };
        
        switch (feedbackType)
        {
            case "helpful":
                evt = evt with { NpsScore = feedbackValue == "yes" ? 8 : 3 };
                break;
            case "action":
                evt = evt with { AddedDescriptions = feedbackValue };
                break;
            case "nps":
                if (int.TryParse(feedbackValue, out var nps) && nps >= 1 && nps <= 10)
                {
                    evt = evt with { NpsScore = nps };
                }
                else
                {
                    return FeedbackResult.Invalid("NPS muss zwischen 1 und 10 liegen");
                }
                break;
            default:
                return FeedbackResult.Invalid($"Unbekannter Feedback-Typ: {feedbackType}");
        }
        
        // Log telemetry
        await _telemetry.LogEventAsync(evt);
        
        // Store feedback
        await StoreFeedbackAsync(feedbackId, feedbackType, feedbackValue, context);
        
        return FeedbackResult.Success($"Danke für Ihr Feedback! ({feedbackType}: {feedbackValue})");
    }
    
    /// <summary>
    /// Processes structured feedback from MCP tool.
    /// </summary>
    public async Task<FeedbackResult> ProcessStructuredFeedbackAsync(StructuredFeedback feedback)
    {
        // Validate
        if (feedback.NpsScore.HasValue && (feedback.NpsScore < 1 || feedback.NpsScore > 10))
        {
            return FeedbackResult.Invalid("NPS muss zwischen 1 und 10 liegen");
        }
        
        // Create telemetry event
        var evt = new UserFeedbackEvent
        {
            NpsScore = feedback.NpsScore,
            AddedDescriptions = feedback.AddedDescriptions,
            WouldUseAgain = feedback.WouldUseAgain,
            FreeTextComment = feedback.Comment,
            FeedbackSource = "api_call"
        };
        
        await _telemetry.LogEventAsync(evt);
        
        // Store feedback
        var feedbackId = feedback.FeedbackId ?? GenerateFeedbackId();
        await StoreFeedbackAsync(feedbackId, "structured", JsonSerializer.Serialize(feedback), null);
        
        return FeedbackResult.Success("Danke für Ihr ausführliches Feedback!");
    }
    
    private void StoreContext(string feedbackId, GapAnalysisContext context)
    {
        var contextFile = Path.Combine(_feedbackDirectory, $"context-{feedbackId}.json");
        var json = JsonSerializer.Serialize(new
        {
            FeedbackId = feedbackId,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            Context = context
        });
        File.WriteAllText(contextFile, json);
    }
    
    private GapAnalysisContext? LoadContext(string feedbackId)
    {
        var contextFile = Path.Combine(_feedbackDirectory, $"context-{feedbackId}.json");
        if (!File.Exists(contextFile)) return null;
        
        try
        {
            var json = File.ReadAllText(contextFile);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            
            // Check expiration
            if (root.TryGetProperty("ExpiresAt", out var expiresAt))
            {
                if (expiresAt.GetDateTime() < DateTime.UtcNow)
                {
                    File.Delete(contextFile);
                    return null;
                }
            }
            
            if (root.TryGetProperty("Context", out var contextProp))
            {
                return JsonSerializer.Deserialize<GapAnalysisContext>(contextProp.GetRawText());
            }
        }
        catch
        {
            // Ignore parsing errors
        }
        
        return null;
    }
    
    private async Task StoreFeedbackAsync(
        string feedbackId, 
        string feedbackType, 
        string feedbackValue,
        GapAnalysisContext? context)
    {
        var feedbackFile = Path.Combine(_feedbackDirectory, $"feedback-{DateTime.UtcNow:yyyy-MM-dd}.jsonl");
        var entry = JsonSerializer.Serialize(new
        {
            Timestamp = DateTime.UtcNow,
            FeedbackId = feedbackId,
            Type = feedbackType,
            Value = feedbackValue,
            Context = context
        });
        
        await File.AppendAllTextAsync(feedbackFile, entry + Environment.NewLine);
    }
}

/// <summary>
/// Context stored with feedback for correlation
/// </summary>
public class GapAnalysisContext
{
    public string? ModelName { get; init; }
    public int TableCount { get; init; }
    public int ColumnCount { get; init; }
    public double TableCoveragePercent { get; init; }
    public double ColumnCoveragePercent { get; init; }
    public int RecommendationsCount { get; init; }
    public DateTime GeneratedAt { get; init; }
}

/// <summary>
/// Structured feedback from MCP tool
/// </summary>
public record StructuredFeedback
{
    public string? FeedbackId { get; init; }
    public int? NpsScore { get; init; }
    public string? AddedDescriptions { get; init; } // "yes", "no", "plan_to"
    public bool? WouldUseAgain { get; init; }
    public string? Comment { get; init; }
}

/// <summary>
/// Result of feedback processing
/// </summary>
public class FeedbackResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    
    public static FeedbackResult Success(string message) => new() { IsSuccess = true, Message = message };
    public static FeedbackResult Invalid(string message) => new() { IsSuccess = false, Message = message };
}

