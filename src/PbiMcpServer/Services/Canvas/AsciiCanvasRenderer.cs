using System.Text;
using PbiMcpServer.Models.Canvas;

namespace PbiMcpServer.Services.Canvas;

/// <summary>
/// Renders ASCII art visualization of report page canvas.
/// </summary>
public interface IAsciiCanvasRenderer
{
    /// <summary>
    /// Render a page canvas as ASCII art.
    /// </summary>
    string RenderPage(PageCanvasResult page);
    
    /// <summary>
    /// Render a summary of all pages as ASCII art.
    /// </summary>
    string RenderSummary(List<PageCanvasResult> pages, DesignOverview? overview);
}

/// <summary>
/// Implementation of ASCII canvas rendering.
/// </summary>
public class AsciiCanvasRenderer : IAsciiCanvasRenderer
{
    // ASCII canvas dimensions
    private const int CanvasWidth = 78;
    private const int CanvasHeight = 35;
    private const char EmptyChar = ' ';
    private const char BorderChar = '│';
    private const char CornerTL = '┌';
    private const char CornerTR = '┐';
    private const char CornerBL = '└';
    private const char CornerBR = '┘';
    private const char HorizontalLine = '─';
    private const char OverlapMarker = '⚠';

    public string RenderPage(PageCanvasResult page)
    {
        var sb = new StringBuilder();
        
        // Header
        sb.AppendLine($"╔{"".PadRight(CanvasWidth, '═')}╗");
        sb.AppendLine($"║ PAGE: {TruncateString(page.PageName, 40)} ({page.Dimensions})".PadRight(CanvasWidth + 1) + "║");
        sb.AppendLine($"╠{"".PadRight(CanvasWidth, '═')}╣");
        
        // Create ASCII canvas grid
        var canvas = CreateEmptyCanvas();
        
        // Scale factors
        var scaleX = (double)(CanvasWidth - 4) / page.Dimensions.Width;
        var scaleY = (double)(CanvasHeight - 2) / page.Dimensions.Height;
        
        // Place visuals on canvas (sorted by z-index to handle overlaps)
        foreach (var visual in page.Visuals.OrderBy(v => v.ZIndex))
        {
            PlaceVisual(canvas, visual, scaleX, scaleY);
        }
        
        // Mark overlaps
        foreach (var overlap in page.Overlaps)
        {
            var v1 = page.Visuals.FirstOrDefault(v => v.Index == overlap.Visual1Index);
            var v2 = page.Visuals.FirstOrDefault(v => v.Index == overlap.Visual2Index);
            if (v1 != null && v2 != null)
            {
                MarkOverlap(canvas, v1, v2, scaleX, scaleY);
            }
        }
        
        // Render canvas to string
        foreach (var row in canvas)
        {
            sb.Append("║ ");
            sb.Append(new string(row));
            sb.AppendLine(" ║");
        }
        
        // Footer with legend and stats
        sb.AppendLine($"╠{"".PadRight(CanvasWidth, '═')}╣");
        
        // Visual type legend
        var visualTypes = page.Visuals
            .GroupBy(v => v.TypeLabel)
            .OrderByDescending(g => g.Count())
            .Take(6)
            .Select(g => $"{g.Key}={g.Count()}")
            .ToList();
        var legend = string.Join(" ", visualTypes);
        sb.AppendLine($"║ Types: {TruncateString(legend, CanvasWidth - 10)}".PadRight(CanvasWidth + 1) + "║");
        
        // Stats line
        var stats = $"📊 Visuals: {page.Visuals.Count} | 🎛️ Slicers: {page.SlicerCount} | 🔍 Filters: {page.FilterCounts.Total}";
        if (page.Overlaps.Count > 0)
        {
            stats += $" | ⚠️ Overlaps: {page.Overlaps.Count}";
        }
        sb.AppendLine($"║ {TruncateString(stats, CanvasWidth - 2)}".PadRight(CanvasWidth + 1) + "║");
        
        // Design score with breakdown transparency
        var breakdown = page.ScoreBreakdown;
        sb.AppendLine($"║ Design Score: {page.DesignScore}/100".PadRight(CanvasWidth + 1) + "║");
        
        // Show score calculation breakdown
        sb.AppendLine($"╠{"".PadRight(CanvasWidth, '─')}╣");
        sb.AppendLine($"║ SCORE BREAKDOWN (How criteria contribute to the score):".PadRight(CanvasWidth + 1) + "║");
        sb.AppendLine($"║   Coverage: {breakdown.VisualCoveragePercent:F1}% (optimal: 55%)".PadRight(CanvasWidth + 1) + "║");
        sb.AppendLine($"║   • Density:   {breakdown.DensityRaw,3}/100 × {breakdown.DensityWeight}% = {breakdown.DensityContribution,5:F1} pts".PadRight(CanvasWidth + 1) + "║");
        sb.AppendLine($"║   • Alignment: {breakdown.AlignmentRaw,3}/100 × {breakdown.AlignmentWeight}% = {breakdown.AlignmentContribution,5:F1} pts".PadRight(CanvasWidth + 1) + "║");
        sb.AppendLine($"║   • Balance:   {breakdown.BalanceRaw,3}/100 × {breakdown.BalanceWeight}% = {breakdown.BalanceContribution,5:F1} pts".PadRight(CanvasWidth + 1) + "║");
        sb.AppendLine($"║   ─────────────────────────────────────────────────────".PadRight(CanvasWidth + 1) + "║");
        sb.AppendLine($"║   Base Score: {breakdown.BaseScore}/100".PadRight(CanvasWidth + 1) + "║");
        if (breakdown.OverlapCount > 0)
        {
            sb.AppendLine($"║   Overlap Penalty: -{breakdown.OverlapPenalty} pts ({breakdown.OverlapCount} overlaps, max -40)".PadRight(CanvasWidth + 1) + "║");
        }
        sb.AppendLine($"║   FINAL SCORE: {breakdown.FinalScore}/100".PadRight(CanvasWidth + 1) + "║");
        
        sb.AppendLine($"╚{"".PadRight(CanvasWidth, '═')}╝");
        
        return sb.ToString();
    }

    public string RenderSummary(List<PageCanvasResult> pages, DesignOverview? overview)
    {
        var sb = new StringBuilder();
        
        sb.AppendLine("╔════════════════════════════════════════════════════════════════════════════╗");
        sb.AppendLine("║                        REPORT CANVAS SUMMARY                               ║");
        sb.AppendLine("╠════════════════════════════════════════════════════════════════════════════╣");
        
        // Pages overview
        sb.AppendLine($"║ Pages: {pages.Count}".PadRight(79) + "║");
        sb.AppendLine("║".PadRight(79) + "║");
        
        // Page table header - extended with breakdown details
        sb.AppendLine("║  # │ Page Name                │ Score │ (Den+Aln+Bal-Ovr) │ Issues       ║");
        sb.AppendLine("║────┼──────────────────────────┼───────┼───────────────────┼──────────────║");
        
        foreach (var page in pages.OrderBy(p => p.Ordinal))
        {
            var pageName = TruncateString(page.PageName, 24);
            var issues = page.Overlaps.Count > 0 ? $"⚠️ {page.Overlaps.Count} overlap" : "OK";
            var b = page.ScoreBreakdown;
            var breakdownStr = $"{(int)b.DensityContribution}+{(int)b.AlignmentContribution}+{(int)b.BalanceContribution}-{b.OverlapPenalty}";
            
            sb.AppendLine($"║ {page.Ordinal,2} │ {pageName,-24} │ {page.DesignScore,5} │ {breakdownStr,17} │ {issues,-12} ║");
        }
        
        sb.AppendLine("╠════════════════════════════════════════════════════════════════════════════╣");
        
        // Design overview
        if (overview != null)
        {
            sb.AppendLine($"║ DESIGN OVERVIEW                                                            ║");
            sb.AppendLine($"║ Overall Score: {overview.OverallScore}/100".PadRight(79) + "║");
            sb.AppendLine($"║ • Density: {overview.ScoreBreakdown.Density}  • Alignment: {overview.ScoreBreakdown.Alignment}  • Balance: {overview.ScoreBreakdown.Balance}".PadRight(79) + "║");
            sb.AppendLine($"║ Total Visuals: {overview.TotalVisuals}  |  Total Overlaps: {overview.TotalOverlaps}".PadRight(79) + "║");
            
            if (overview.Issues.Count > 0)
            {
                sb.AppendLine("║".PadRight(79) + "║");
                sb.AppendLine("║ ISSUES:".PadRight(79) + "║");
                foreach (var issue in overview.Issues.Take(5))
                {
                    var icon = issue.Severity == "high" ? "🔴" : issue.Severity == "medium" ? "🟡" : "🔵";
                    var issueText = $"{icon} [{issue.PageName}] {issue.Issue}";
                    sb.AppendLine($"║   {TruncateString(issueText, 74)}".PadRight(79) + "║");
                }
                if (overview.Issues.Count > 5)
                {
                    sb.AppendLine($"║   ... and {overview.Issues.Count - 5} more issue(s)".PadRight(79) + "║");
                }
            }
            
            if (overview.Recommendations.Count > 0)
            {
                sb.AppendLine("║".PadRight(79) + "║");
                sb.AppendLine("║ RECOMMENDATIONS:".PadRight(79) + "║");
                foreach (var rec in overview.Recommendations.Take(4))
                {
                    sb.AppendLine($"║   • {TruncateString(rec, 72)}".PadRight(79) + "║");
                }
            }
        }
        
        sb.AppendLine("╚════════════════════════════════════════════════════════════════════════════╝");
        
        return sb.ToString();
    }

    private static char[][] CreateEmptyCanvas()
    {
        var canvas = new char[CanvasHeight][];
        for (int i = 0; i < CanvasHeight; i++)
        {
            canvas[i] = new char[CanvasWidth - 2];
            Array.Fill(canvas[i], EmptyChar);
        }
        return canvas;
    }

    private static void PlaceVisual(char[][] canvas, VisualCanvasItem visual, double scaleX, double scaleY)
    {
        // Scale visual coordinates to canvas
        var x1 = (int)(visual.X * scaleX);
        var y1 = (int)(visual.Y * scaleY);
        var x2 = (int)((visual.X + visual.Width) * scaleX);
        var y2 = (int)((visual.Y + visual.Height) * scaleY);
        
        // Clamp to canvas bounds
        x1 = Math.Max(0, Math.Min(canvas[0].Length - 1, x1));
        y1 = Math.Max(0, Math.Min(canvas.Length - 1, y1));
        x2 = Math.Max(x1 + 1, Math.Min(canvas[0].Length - 1, x2));
        y2 = Math.Max(y1 + 1, Math.Min(canvas.Length - 1, y2));
        
        // Minimum visual size
        if (x2 - x1 < 3) x2 = Math.Min(canvas[0].Length - 1, x1 + 3);
        if (y2 - y1 < 2) y2 = Math.Min(canvas.Length - 1, y1 + 2);
        
        // Draw visual border
        // Top border
        if (y1 < canvas.Length)
        {
            canvas[y1][x1] = CornerTL;
            for (int x = x1 + 1; x < x2 - 1 && x < canvas[0].Length; x++)
                canvas[y1][x] = HorizontalLine;
            if (x2 - 1 < canvas[0].Length)
                canvas[y1][x2 - 1] = CornerTR;
        }
        
        // Bottom border
        if (y2 - 1 < canvas.Length)
        {
            canvas[y2 - 1][x1] = CornerBL;
            for (int x = x1 + 1; x < x2 - 1 && x < canvas[0].Length; x++)
                canvas[y2 - 1][x] = HorizontalLine;
            if (x2 - 1 < canvas[0].Length)
                canvas[y2 - 1][x2 - 1] = CornerBR;
        }
        
        // Side borders
        for (int y = y1 + 1; y < y2 - 1 && y < canvas.Length; y++)
        {
            canvas[y][x1] = BorderChar;
            if (x2 - 1 < canvas[0].Length)
                canvas[y][x2 - 1] = BorderChar;
        }
        
        // Place type label in center
        var label = visual.TypeLabel.Length > x2 - x1 - 2 
            ? visual.TypeLabel[..(x2 - x1 - 2)] 
            : visual.TypeLabel;
        
        var centerY = y1 + (y2 - y1) / 2;
        var centerX = x1 + (x2 - x1 - label.Length) / 2;
        
        if (centerY > 0 && centerY < canvas.Length - 1)
        {
            for (int i = 0; i < label.Length && centerX + i < canvas[0].Length; i++)
            {
                if (centerX + i > x1 && centerX + i < x2 - 1)
                    canvas[centerY][centerX + i] = label[i];
            }
        }
    }

    private static void MarkOverlap(char[][] canvas, VisualCanvasItem v1, VisualCanvasItem v2, double scaleX, double scaleY)
    {
        // Find overlap region
        var left = Math.Max(v1.X, v2.X);
        var right = Math.Min(v1.X + v1.Width, v2.X + v2.Width);
        var top = Math.Max(v1.Y, v2.Y);
        var bottom = Math.Min(v1.Y + v1.Height, v2.Y + v2.Height);
        
        if (right <= left || bottom <= top)
            return;
        
        // Scale to canvas
        var cx = (int)((left + (right - left) / 2) * scaleX);
        var cy = (int)((top + (bottom - top) / 2) * scaleY);
        
        // Place overlap marker
        if (cy >= 0 && cy < canvas.Length && cx >= 0 && cx < canvas[0].Length)
        {
            canvas[cy][cx] = OverlapMarker;
        }
    }

    private static string TruncateString(string str, int maxLength)
    {
        if (string.IsNullOrEmpty(str))
            return string.Empty;
        
        return str.Length <= maxLength ? str : str[..(maxLength - 3)] + "...";
    }
}


