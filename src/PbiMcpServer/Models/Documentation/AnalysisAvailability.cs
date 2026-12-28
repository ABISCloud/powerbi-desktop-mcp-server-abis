namespace PbiMcpServer.Models.Documentation;

public enum AnalysisAvailabilityStatus
{
    Available = 0,
    NotAvailable = 1,
    Skipped = 2
}

public sealed class AnalysisAvailability
{
    public required AnalysisAvailabilityStatus Status { get; init; }

    /// <summary>
    /// Required for NotAvailable/Skipped. Must be empty for Available.
    /// </summary>
    public string? Reason { get; init; }

    public static AnalysisAvailability Available() => new() { Status = AnalysisAvailabilityStatus.Available };

    public static AnalysisAvailability NotAvailable(string reason) => new()
    {
        Status = AnalysisAvailabilityStatus.NotAvailable,
        Reason = string.IsNullOrWhiteSpace(reason)
            ? throw new ArgumentException("Reason is required for NotAvailable.", nameof(reason))
            : reason
    };

    public static AnalysisAvailability Skipped(string reason) => new()
    {
        Status = AnalysisAvailabilityStatus.Skipped,
        Reason = string.IsNullOrWhiteSpace(reason)
            ? throw new ArgumentException("Reason is required for Skipped.", nameof(reason))
            : reason
    };

    public void ValidateOrThrow()
    {
        if (Status == AnalysisAvailabilityStatus.Available)
        {
            if (!string.IsNullOrWhiteSpace(Reason))
            {
                throw new InvalidOperationException("Availability.Reason must be empty when Status is Available.");
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(Reason))
        {
            throw new InvalidOperationException($"Availability.Reason is required when Status is {Status}.");
        }
    }
}
