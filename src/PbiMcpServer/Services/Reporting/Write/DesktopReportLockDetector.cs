using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Reporting.Write;

/// <summary>
/// Detects whether Power BI Desktop currently holds report.json open, to refuse writes that
/// would race with Desktop's own save and silently clobber one or the other.
///
/// PRIMARY signal: an exclusive-open probe on report.json itself -- Desktop holds a share-violating
/// handle on the whole PBIP folder tree while a project is loaded live, so this is authoritative.
/// SECONDARY signal: PortDiscoveryService cannot map a report path to a specific open file (it only
/// correlates AS workspace folder to port to database name), so it is used only to add an advisory
/// warning ("some Desktop instance is running"), never as the write-blocking gate.
/// </summary>
public sealed class DesktopReportLockDetector
{
    private readonly PortDiscoveryService _portDiscovery;
    private readonly FileLogger? _logger;

    public DesktopReportLockDetector(PortDiscoveryService portDiscovery, FileLogger? logger = null)
    {
        _portDiscovery = portDiscovery;
        _logger = logger;
    }

    public bool IsReportJsonLocked(string reportJsonPath)
    {
        if (!File.Exists(reportJsonPath))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(reportJsonPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>
    /// Advisory only -- true if some Power BI Desktop AS instance is currently connected, which does not
    /// prove it holds THIS report open, but warrants extra caution.
    /// </summary>
    public bool AnyLiveDesktopSessionDetected()
    {
        try
        {
            return _portDiscovery.GetAllPortInfo().Any(p => p.IsConnected);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
