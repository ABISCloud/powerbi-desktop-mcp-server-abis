namespace PbiMcpServer.Infrastructure.Configuration;

/// <summary>
/// Feature flags for Reporting Stream capabilities
/// </summary>
public class ReportingFeatureFlags
{
    public bool ReportingStreamEnabled { get; set; } = false;
    public bool ReportingCrudEnabled { get; set; } = false;

    /// <summary>
    /// Creates feature flags from environment variables
    /// </summary>
    public static ReportingFeatureFlags FromEnvironment()
    {
        return new ReportingFeatureFlags
        {
            ReportingStreamEnabled = Environment.GetEnvironmentVariable("REPORTING_STREAM_ENABLED") == "true",
            ReportingCrudEnabled = Environment.GetEnvironmentVariable("REPORTING_CRUD_ENABLED") == "true"
        };
    }
}





















































































