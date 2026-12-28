using System.Globalization;

namespace PbiMcpServer.Infrastructure.Formatting;

/// <summary>
/// Formats date/time values read from the model for tool results.
///
/// A date in a Power BI model has no time zone. It is returned exactly as stored, in ISO 8601 form
/// without a zone designator. Converting it to UTC (as this code used to) treats it as local time
/// and shifts it by the machine's UTC offset: on a CET machine 2024-01-01 00:00 came back as
/// 2023-12-31T23:00:00.000Z, and the agent reasoned about the wrong day.
///
/// The invariant culture keeps the Gregorian calendar and ASCII digits on every machine.
/// </summary>
public static class ModelDateTimeFormat
{
    /// <summary>The model value as stored, for example "2024-01-01T00:00:00.000".</summary>
    public static string Format(DateTime value) =>
        value.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture);

    /// <summary>A value that does carry an offset is a real instant, so it is given in UTC with "Z".</summary>
    public static string Format(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
}
