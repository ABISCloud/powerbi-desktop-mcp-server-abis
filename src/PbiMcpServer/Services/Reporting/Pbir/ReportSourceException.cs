namespace PbiMcpServer.Services.Reporting.Pbir;

/// <summary>A report that cannot be read, with a stable code a caller can act on.</summary>
public sealed class ReportSourceException : Exception
{
    public const string PbirIncomplete = "PBIR_INCOMPLETE";
    public const string PbirInvalidJson = "PBIR_INVALID_JSON";
    public const string PbirEmpty = "PBIR_EMPTY";
    public const string FormatAmbiguous = "REPORT_FORMAT_AMBIGUOUS";
    public const string FormatUnknown = "REPORT_FORMAT_UNKNOWN";

    public ReportSourceException(string code, string message, Exception? inner = null) : base(message, inner)
    {
        Code = code;
    }

    public string Code { get; }
}
