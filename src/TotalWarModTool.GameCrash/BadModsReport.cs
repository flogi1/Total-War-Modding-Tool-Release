namespace TotalWarModTool.GameCrash;

/// <summary>What bad_mods_report.txt says. Record, Table and PackFile are null when the file does not give them. RawText is the text as read.</summary>
public sealed record BadModsReport(string? Record, string? Table, string? PackFile, IReadOnlyList<string> BadMods, string RawText)
{
    /// <summary>True when record, table and pack file are all given.</summary>
    public bool NamesRow => Record is not null && Table is not null && PackFile is not null;
}

public static class BadModsReportParser
{
    private const string RecordKey = "first_invalid_database_record";
    private const string TableKey = "first_invalid_database_table";
    private const string PackFileKey = "first_invalid_packfile";
    private const string BadModsLine = "BadMods";

    /// <summary>Null when the text has neither a known key nor the BadMods line. Never throws for data problems.</summary>
    public static BadModsReport? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var badMods = new List<string>();
        var inBadMods = false;

        // Trim() keeps a byte order mark, so it is removed separately.
        foreach (var line in text.TrimStart('\uFEFF').Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (inBadMods)
            {
                badMods.Add(line);
                continue;
            }

            if (line.Equals(BadModsLine, StringComparison.OrdinalIgnoreCase))
            {
                inBadMods = true;
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            var key = line[..colon].TrimEnd();
            if (IsKnownKey(key))
            {
                values.TryAdd(key, line[(colon + 1)..].TrimStart());
            }
        }

        if (values.Count == 0 && !inBadMods)
        {
            return null;
        }

        return new BadModsReport(Value(RecordKey), Value(TableKey), Value(PackFileKey), badMods, text);

        string? Value(string key) => values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;
    }

    private static bool IsKnownKey(string key) =>
        key.Equals(RecordKey, StringComparison.OrdinalIgnoreCase)
        || key.Equals(TableKey, StringComparison.OrdinalIgnoreCase)
        || key.Equals(PackFileKey, StringComparison.OrdinalIgnoreCase);
}
