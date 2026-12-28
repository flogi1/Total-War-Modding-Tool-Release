namespace TotalWarModTool.Launch;

/// <summary>Name rules for playsets. The messages are for logs and diagnostics; the UI shows its own localized texts.</summary>
public static class PlaysetRules
{
    public const int MaxNameLength = 100;

    /// <summary>Returns null for a usable name, otherwise the reason it is not. The length is measured after trimming.</summary>
    public static string? CheckName(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return "The name is empty.";
        }

        if (trimmed.Any(char.IsControl))
        {
            return "The name must not contain a control character such as a line break.";
        }

        return trimmed.Length > MaxNameLength ? $"The name is too long (at most {MaxNameLength} characters)." : null;
    }

    /// <summary>"Playset 1", "Playset 2" and so on: the first number that no name in <paramref name="existing"/> uses (case-insensitive).</summary>
    public static string NewName(IEnumerable<string> existing)
    {
        var taken = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        for (var number = 1; ; number++)
        {
            var candidate = "Playset " + number;
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>Appends the (localized) suffix to the name and shortens the name first so that the result keeps the length limit.</summary>
    public static string CopyName(string name, string suffix)
    {
        var room = Math.Max(0, MaxNameLength - suffix.Length);
        return (name.Length > room ? name[..room] : name) + suffix;
    }
}
