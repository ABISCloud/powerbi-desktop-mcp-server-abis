using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Feedback;

namespace PbiMcpServer.Capabilities.Utility;

/// <summary>
/// MCP Tool for submitting gap analysis feedback.
/// </summary>
public class SubmitGapAnalysisFeedback : IModelIndependentCapability
{
    private readonly FeedbackService _feedbackService;
    
    public SubmitGapAnalysisFeedback(FeedbackService feedbackService)
    {
        _feedbackService = feedbackService;
    }
    
    public string Name => "model.submitGapAnalysisFeedback";
    
    public static object GetSchema() => new
    {
        name = "submit_gap_analysis_feedback",
        description = "Submit feedback about the gap analysis feature. " +
                      "Use this to report whether the analysis was helpful and what actions you took.",
        inputSchema = new
        {
            type = "object",
            properties = new
            {
                feedback_id = new
                {
                    type = "string",
                    description = "Optional feedback ID from the gap analysis output"
                },
                nps_score = new
                {
                    type = "integer",
                    minimum = 1,
                    maximum = 10,
                    description = "How useful was the gap analysis? (1-10, where 10 is most useful)"
                },
                added_descriptions = new
                {
                    type = "string",
                    @enum = new[] { "yes", "no", "plan_to" },
                    description = "Did you add descriptions based on the analysis?"
                },
                would_use_again = new
                {
                    type = "boolean",
                    description = "Would you use this feature again?"
                },
                comment = new
                {
                    type = "string",
                    description = "Optional free-text comment"
                }
            },
            required = Array.Empty<string>()
        }
    };
    
    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken ct = default)
    {
        var feedback = new StructuredFeedback();
        
        if (parameters.HasValue)
        {
            var root = parameters.Value;
            
            if (root.TryGetProperty("feedback_id", out var feedbackIdProp))
                feedback = feedback with { FeedbackId = feedbackIdProp.GetString() };
            
            if (root.TryGetProperty("nps_score", out var npsProp))
                feedback = feedback with { NpsScore = npsProp.GetInt32() };
            
            if (root.TryGetProperty("added_descriptions", out var addedProp))
                feedback = feedback with { AddedDescriptions = addedProp.GetString() };
            
            if (root.TryGetProperty("would_use_again", out var wouldUseProp))
                feedback = feedback with { WouldUseAgain = wouldUseProp.GetBoolean() };
            
            if (root.TryGetProperty("comment", out var commentProp))
                feedback = feedback with { Comment = commentProp.GetString() };
        }
        
        var result = await _feedbackService.ProcessStructuredFeedbackAsync(feedback);
        
        return new
        {
            success = result.IsSuccess,
            message = result.Message
        };
    }
}

