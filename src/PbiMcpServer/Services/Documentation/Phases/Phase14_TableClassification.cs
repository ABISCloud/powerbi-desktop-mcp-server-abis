using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.Analysis;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 14: Table Classification Summary
/// Runs smart classification (Fact/Dim/Date/Bridge/etc.) and stores a summary for documentation.
/// </summary>
public class Phase14_TableClassification : IAnalysisPhase
{
    private readonly ITableClassificationService _classificationService;
    private readonly ILogger<Phase14_TableClassification>? _logger;

    public Phase14_TableClassification(
        ITableClassificationService classificationService,
        ILogger<Phase14_TableClassification>? logger = null)
    {
        _classificationService = classificationService;
        _logger = logger;
    }

    public string PhaseName => "Table Classification";
    public int PhaseNumber => 14;

    public async Task<PhaseResult> ExecuteAsync(AnalysisContext context, CancellationToken cancellationToken = default)
    {
        var result = new PhaseResult
        {
            PhaseName = PhaseName,
            PhaseNumber = PhaseNumber
        };

        try
        {
            _logger?.LogInformation("Phase 14: Table Classification started");

            var model = context.Model ?? throw new InvalidOperationException("Model is required for table classification.");
            var classifications = await _classificationService.ClassifyTablesAsync(model, cancellationToken);

            var summary = new TableClassificationSummary
            {
                CountsByCategory = classifications
                    .GroupBy(c => c.Category.ToString())
                    .ToDictionary(g => g.Key, g => g.Count()),
                FactTables = classifications.Where(c => c.Category == TableCategory.Fact).Select(c => c.TableName).ToList(),
                DimensionTables = classifications.Where(c => c.Category == TableCategory.Dimension).Select(c => c.TableName).ToList(),
                BridgeTables = classifications.Where(c => c.Category == TableCategory.Bridge).Select(c => c.TableName).ToList(),
                DateTables = classifications.Where(c => c.Category == TableCategory.Date).Select(c => c.TableName).ToList()
            };

            context.SetData("tableClassificationSummary", summary);

            result.Success = true;
            result.Data = summary;

            _logger?.LogInformation(
                "Phase 14 complete: Facts={Facts}, Dimensions={Dims}, Bridges={Bridges}, Dates={Dates}",
                summary.FactTables.Count,
                summary.DimensionTables.Count,
                summary.BridgeTables.Count,
                summary.DateTables.Count);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Phase 14 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }
}







