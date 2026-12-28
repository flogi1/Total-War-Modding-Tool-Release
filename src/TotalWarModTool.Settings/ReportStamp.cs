using System.Globalization;

namespace TotalWarModTool.Settings;

/// <summary>Size and write time of a crash report the user has seen.</summary>
public sealed record ReportStamp(long Length, DateTime LastWriteTimeUtc)
{
    // The round-trip format, with the fraction optional.
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK";

    /// <summary>"&lt;Length&gt;|&lt;LastWriteTimeUtc, round-trip format&gt;", invariant culture.</summary>
    public string ToFileText() =>
        string.Create(CultureInfo.InvariantCulture, $"{Length}|{LastWriteTimeUtc:O}");

    /// <summary>Null for anything else: no '|', a negative or non-numeric length, a time that does not parse or is not UTC.</summary>
    public static ReportStamp? TryParse(string? text)
    {
        if (text?.Split('|') is not [var lengthText, var timeText]
            || !long.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out var length)
            || !DateTime.TryParseExact(timeText, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            || time.Kind != DateTimeKind.Utc)
        {
            return null;
        }

        return new ReportStamp(length, time);
    }
}
