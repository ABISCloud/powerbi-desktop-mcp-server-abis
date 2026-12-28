using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Canvas;

namespace PbiMcpServer.Services.Canvas;

/// <summary>
/// Analyzes report design quality based on canvas data.
/// Calculates density, alignment, and balance scores.
/// </summary>
public interface IDesignAnalyzerService
{
    /// <summary>
    /// Analyze design quality for a single page.
    /// </summary>
    (int Score, List<string> Notes) AnalyzePageDesign(PageCanvasResult page);
    
    /// <summary>
    /// Analyze design quality for a single page with full score breakdown for transparency.
    /// </summary>
    (int Score, List<string> Notes, PageScoreBreakdown Breakdown) AnalyzePageDesignWithBreakdown(PageCanvasResult page);
    
    /// <summary>
    /// Generate overall design overview across all pages.
    /// </summary>
    DesignOverview GenerateDesignOverview(List<PageCanvasResult> pages);
}

/// <summary>
/// Implementation of design analysis algorithms.
/// </summary>
public class DesignAnalyzerService : IDesignAnalyzerService
{
    private readonly ILogger<DesignAnalyzerService>? _logger;
    
    // Design constants
    private const double OptimalDensity = 0.55; // 55% visual coverage is optimal
    private const int GridSize = 10; // Alignment grid size in pixels
    private const int AlignmentThreshold = 5; // Pixels tolerance for alignment
    private const int HighDensityThreshold = 12; // Visuals per page considered high
    private const int LowDensityThreshold = 3; // Visuals per page considered low

    public DesignAnalyzerService(ILogger<DesignAnalyzerService>? logger = null)
    {
        _logger = logger;
    }

    public (int Score, List<string> Notes) AnalyzePageDesign(PageCanvasResult page)
    {
        var (score, notes, _) = AnalyzePageDesignWithBreakdown(page);
        return (score, notes);
    }
    
    /// <summary>
    /// Analyze page design and return full score breakdown for transparency.
    /// </summary>
    public (int Score, List<string> Notes, PageScoreBreakdown Breakdown) AnalyzePageDesignWithBreakdown(PageCanvasResult page)
    {
        var notes = new List<string>();
        
        // Calculate visual coverage for transparency
        var visualCoveragePercent = CalculateVisualCoverage(page);
        
        // Calculate individual scores
        var densityScore = CalculateDensityScore(page, notes);
        var alignmentScore = CalculateAlignmentScore(page, notes);
        var balanceScore = CalculateBalanceScore(page, notes);
        
        // Calculate weighted contributions
        var densityContribution = densityScore * 0.35;
        var alignmentContribution = alignmentScore * 0.25;
        var balanceContribution = balanceScore * 0.40;
        
        // Base score before overlap penalty
        var baseScore = (int)(densityContribution + alignmentContribution + balanceContribution);
        
        // Check for overlaps
        if (page.Overlaps.Count > 0)
        {
            notes.Add($"⚠️ {page.Overlaps.Count} overlapping visual pair(s) detected");
        }
        
        // Check visual count
        if (page.Visuals.Count > HighDensityThreshold)
        {
            notes.Add($"Consider reducing visual count ({page.Visuals.Count} visuals - high density)");
        }
        else if (page.Visuals.Count < LowDensityThreshold && page.Visuals.Count > 0)
        {
            notes.Add($"Page has few visuals ({page.Visuals.Count}) - consider adding more content");
        }
        
        // Calculate overlap penalty with sliding scale (capped at 40 points max)
        // Formula: min(40, sqrt(overlaps) * 6) - more overlaps have diminishing penalty impact
        var overlapPenalty = page.Overlaps.Count > 0 
            ? Math.Min(40, (int)(Math.Sqrt(page.Overlaps.Count) * 6))
            : 0;
        
        // Final score
        var finalScore = Math.Max(0, Math.Min(100, baseScore - overlapPenalty));
        
        if (notes.Count == 0)
        {
            notes.Add("Well-designed page layout");
        }
        
        var breakdown = new PageScoreBreakdown
        {
            DensityRaw = densityScore,
            DensityContribution = densityContribution,
            AlignmentRaw = alignmentScore,
            AlignmentContribution = alignmentContribution,
            BalanceRaw = balanceScore,
            BalanceContribution = balanceContribution,
            BaseScore = baseScore,
            OverlapCount = page.Overlaps.Count,
            OverlapPenalty = overlapPenalty,
            FinalScore = finalScore,
            VisualCoveragePercent = visualCoveragePercent
        };
        
        return (finalScore, notes, breakdown);
    }
    
    private static double CalculateVisualCoverage(PageCanvasResult page)
    {
        if (page.Visuals.Count == 0) return 0;
        
        var pageArea = (double)page.Dimensions.Width * page.Dimensions.Height;
        if (pageArea <= 0) return 0;
        
        var visualArea = page.Visuals.Sum(v => v.Width * v.Height);
        return Math.Round(visualArea / pageArea * 100, 1);
    }

    public DesignOverview GenerateDesignOverview(List<PageCanvasResult> pages)
    {
        var issues = new List<DesignIssue>();
        var recommendations = new List<string>();
        
        var totalVisuals = 0;
        var totalOverlaps = 0;
        var totalDensityScore = 0;
        var totalAlignmentScore = 0;
        var totalBalanceScore = 0;
        
        foreach (var page in pages)
        {
            totalVisuals += page.Visuals.Count;
            totalOverlaps += page.Overlaps.Count;
            
            // Calculate scores for this page
            var (_, notes) = AnalyzePageDesign(page);
            
            // Calculate component scores
            var densityScore = CalculateDensityScore(page, new List<string>());
            var alignmentScore = CalculateAlignmentScore(page, new List<string>());
            var balanceScore = CalculateBalanceScore(page, new List<string>());
            
            totalDensityScore += densityScore;
            totalAlignmentScore += alignmentScore;
            totalBalanceScore += balanceScore;
            
            // Add issues
            if (page.Overlaps.Count > 0)
            {
                issues.Add(new DesignIssue
                {
                    Severity = page.Overlaps.Count > 3 ? "high" : "medium",
                    PageName = page.PageName,
                    Issue = $"{page.Overlaps.Count} overlapping visual(s) detected"
                });
            }
            
            if (page.Visuals.Count > HighDensityThreshold)
            {
                issues.Add(new DesignIssue
                {
                    Severity = "medium",
                    PageName = page.PageName,
                    Issue = $"High visual density ({page.Visuals.Count} visuals)"
                });
            }
            
            if (alignmentScore < 60)
            {
                issues.Add(new DesignIssue
                {
                    Severity = "low",
                    PageName = page.PageName,
                    Issue = "Poor visual alignment to grid"
                });
            }
            
            if (balanceScore < 50)
            {
                issues.Add(new DesignIssue
                {
                    Severity = "low",
                    PageName = page.PageName,
                    Issue = "Unbalanced visual distribution"
                });
            }
        }
        
        // Calculate averages
        var pageCount = Math.Max(1, pages.Count);
        var avgDensity = totalDensityScore / pageCount;
        var avgAlignment = totalAlignmentScore / pageCount;
        var avgBalance = totalBalanceScore / pageCount;
        
        // Overall score
        var overallScore = (int)((avgDensity * 0.35) + (avgAlignment * 0.25) + (avgBalance * 0.40));
        overallScore -= Math.Min(20, totalOverlaps * 3); // Penalty for overlaps
        overallScore = Math.Max(0, Math.Min(100, overallScore));
        
        // Generate recommendations
        if (totalOverlaps > 0)
        {
            recommendations.Add($"Fix {totalOverlaps} overlapping visual(s) across the report");
        }
        
        var highDensityPages = pages.Where(p => p.Visuals.Count > HighDensityThreshold).ToList();
        if (highDensityPages.Count > 0)
        {
            var pageNames = string.Join(", ", highDensityPages.Select(p => $"'{p.PageName}'"));
            recommendations.Add($"Consider reducing visual count on: {pageNames}");
        }
        
        if (avgAlignment < 70)
        {
            recommendations.Add("Align visuals to a consistent grid for cleaner appearance");
        }
        
        if (avgBalance < 60)
        {
            recommendations.Add("Distribute visuals more evenly across page areas");
        }
        
        var slicerCount = pages.Sum(p => p.SlicerCount);
        if (slicerCount > pages.Count * 4)
        {
            recommendations.Add($"High slicer count ({slicerCount}) - consider consolidating filters");
        }
        
        if (recommendations.Count == 0)
        {
            recommendations.Add("Overall good design - no major issues detected");
        }
        
        return new DesignOverview
        {
            OverallScore = overallScore,
            ScoreBreakdown = new DesignScoreBreakdown
            {
                Density = avgDensity,
                Alignment = avgAlignment,
                Balance = avgBalance
            },
            Issues = issues,
            Recommendations = recommendations,
            TotalVisuals = totalVisuals,
            TotalOverlaps = totalOverlaps
        };
    }

    private static int CalculateDensityScore(PageCanvasResult page, List<string> notes)
    {
        if (page.Visuals.Count == 0)
        {
            notes.Add("Page has no visuals");
            return 50; // Empty page gets average score
        }
        
        var pageArea = (double)page.Dimensions.Width * page.Dimensions.Height;
        if (pageArea <= 0) return 50;
        
        var visualArea = page.Visuals.Sum(v => v.Width * v.Height);
        var density = visualArea / pageArea;
        
        // Score based on distance from optimal density
        var deviation = Math.Abs(OptimalDensity - density);
        var score = (int)((1 - deviation) * 100);
        score = Math.Max(0, Math.Min(100, score));
        
        if (density > 0.75)
        {
            notes.Add("Visual coverage is very high (>75%) - consider reducing");
        }
        else if (density < 0.25)
        {
            notes.Add("Visual coverage is low (<25%) - consider adding content");
        }
        
        return score;
    }

    private static int CalculateAlignmentScore(PageCanvasResult page, List<string> notes)
    {
        if (page.Visuals.Count == 0)
            return 100;
        
        var alignedCount = 0;
        
        foreach (var visual in page.Visuals)
        {
            var xAligned = visual.X % GridSize < AlignmentThreshold || (GridSize - visual.X % GridSize) < AlignmentThreshold;
            var yAligned = visual.Y % GridSize < AlignmentThreshold || (GridSize - visual.Y % GridSize) < AlignmentThreshold;
            
            if (xAligned && yAligned)
                alignedCount++;
        }
        
        var score = (int)((double)alignedCount / page.Visuals.Count * 100);
        
        if (score < 50)
        {
            notes.Add("Many visuals not aligned to grid");
        }
        
        return score;
    }

    private static int CalculateBalanceScore(PageCanvasResult page, List<string> notes)
    {
        if (page.Visuals.Count == 0)
            return 100;
        
        var pageCenterX = page.Dimensions.Width / 2.0;
        var pageCenterY = page.Dimensions.Height / 2.0;
        
        double leftWeight = 0, rightWeight = 0, topWeight = 0, bottomWeight = 0;
        
        foreach (var visual in page.Visuals)
        {
            var visualCenterX = visual.X + visual.Width / 2;
            var visualCenterY = visual.Y + visual.Height / 2;
            var visualArea = visual.Width * visual.Height;
            
            if (visualCenterX < pageCenterX)
                leftWeight += visualArea;
            else
                rightWeight += visualArea;
            
            if (visualCenterY < pageCenterY)
                topWeight += visualArea;
            else
                bottomWeight += visualArea;
        }
        
        // Calculate horizontal balance
        var maxHorizontal = Math.Max(leftWeight, rightWeight);
        var horizontalBalance = maxHorizontal > 0 
            ? 100 - Math.Abs(leftWeight - rightWeight) / maxHorizontal * 100 
            : 100;
        
        // Calculate vertical balance
        var maxVertical = Math.Max(topWeight, bottomWeight);
        var verticalBalance = maxVertical > 0 
            ? 100 - Math.Abs(topWeight - bottomWeight) / maxVertical * 100 
            : 100;
        
        var score = (int)((horizontalBalance + verticalBalance) / 2);
        
        if (score < 50)
        {
            notes.Add("Visuals are unevenly distributed");
        }
        
        return Math.Max(0, Math.Min(100, score));
    }
}


