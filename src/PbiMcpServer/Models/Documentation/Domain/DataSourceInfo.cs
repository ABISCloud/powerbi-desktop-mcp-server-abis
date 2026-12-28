using System;

namespace PbiMcpServer.Models.Documentation.Domain;

/// <summary>
/// Extracted data source metadata from Power Query M-code.
/// </summary>
public record DataSourceInfo(
    string TableName,
    string SourceType,           // "ODBC", "SQL Server", "REST API", "SharePoint", "File", etc.
    string ConnectionTarget,     // Server, URL, or file path
    string? Database,
    string? AuthMethod,          // "DSN", "Integrated", "Basic", "OAuth", etc.
    string RawMCodeSnippet)
{
    public DataSourceInfo Validate()
    {
        if (string.IsNullOrWhiteSpace(TableName))
            throw new ArgumentException("TableName is required", nameof(TableName));
        if (string.IsNullOrWhiteSpace(SourceType))
            throw new ArgumentException("SourceType is required", nameof(SourceType));
        if (string.IsNullOrWhiteSpace(ConnectionTarget))
            throw new ArgumentException("ConnectionTarget is required", nameof(ConnectionTarget));
        return this;
    }
}
