using System.Globalization;
using System.Text.RegularExpressions;

namespace PbiMcpServer.Services.Connection;

/// <summary>
/// The sidecar connects to Power BI Desktop on this machine and nowhere else. The connection target
/// can come from an LLM tool argument or from a cached config file, so it is checked here, in one
/// place, before it reaches TOM or ADOMD.
/// </summary>
public static class LocalEndpoint
{
    /// <summary>Text for error messages: what a caller should pass instead.</summary>
    public const string Guidance =
        "Pass the port of a Power BI Desktop instance on this machine, for example 51234 or " +
        "localhost:51234. Use list_ports to see the open instances.";

    private static readonly Regex LoopbackHostAndPort = new(
        @"^(?<host>localhost|127\.0\.0\.1|\[::1\]):(?<port>[0-9]{1,5})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PortOnly = new(@"^[0-9]{1,5}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Accepts "51234", "localhost:51234", "127.0.0.1:51234" or "[::1]:51234" and returns it as
    /// host:port. Host names, remote addresses and connection strings are refused.
    /// </summary>
    public static bool TryNormalize(string? value, out string server)
    {
        server = string.Empty;

        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return false;

        var host = "localhost";
        var portText = text;

        var match = LoopbackHostAndPort.Match(text);
        if (match.Success)
        {
            host = match.Groups["host"].Value.ToLowerInvariant();
            portText = match.Groups["port"].Value;
        }
        else if (!PortOnly.IsMatch(text))
        {
            return false;
        }

        if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port < 1 || port > 65535)
        {
            return false;
        }

        server = $"{host}:{port.ToString(CultureInfo.InvariantCulture)}";
        return true;
    }
}
