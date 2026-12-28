using System;
using System.Collections.Generic;
using System.Linq;

namespace PbiMcpServer.Models.Documentation.Domain;

/// <summary>
/// Result of domain detection, including confidence, signals, and supporting evidence.
/// </summary>
public class DomainDetectionResult
{
    public DomainDetectionResult(
        string industry,
        double confidence,
        IDictionary<string, IDictionary<string, double>> signals,
        DomainEvidence evidence)
    {
        Industry = string.IsNullOrWhiteSpace(industry)
            ? throw new ArgumentException("industry is required", nameof(industry))
            : industry;

        Confidence = confidence;
        Signals = signals ?? throw new ArgumentNullException(nameof(signals));
        Evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
    }

    /// <summary>
    /// The detected industry (e.g., energy_utilities, pharma_qc, manufacturing, finance, generic).
    /// </summary>
    public string Industry { get; }

    /// <summary>
    /// Confidence score between 0.0 and 1.0.
    /// </summary>
    public double Confidence { get; }

    /// <summary>
    /// Individual signal contributions keyed by signal name (source/naming/semantic).
    /// Each signal maps domain -> confidence.
    /// </summary>
    public IDictionary<string, IDictionary<string, double>> Signals { get; }

    /// <summary>
    /// Evidence collected to support the detected domain.
    /// </summary>
    public DomainEvidence Evidence { get; }

    public override string ToString()
    {
        var topSignal = Signals
            .SelectMany(s => s.Value.Select(v => (Signal: s.Key, Domain: v.Key, Score: v.Value)))
            .OrderByDescending(x => x.Score)
            .FirstOrDefault();

        return $"Domain({Industry} @ {Confidence:P1})"
             + (topSignal.Score > 0
                 ? $" via {topSignal.Signal}:{topSignal.Domain}={topSignal.Score:P0}"
                 : string.Empty);
    }
}

/// <summary>
/// Aggregated evidence for the detected domain.
/// </summary>
public class DomainEvidence
{
    public IList<string> TablesMatchingDomain { get; } = new List<string>();
    public IList<string> SourcesMatchingDomain { get; } = new List<string>();
    public IList<string> KeywordsFound { get; } = new List<string>();
}
