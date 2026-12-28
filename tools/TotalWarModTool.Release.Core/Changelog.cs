using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>
/// <c>Readme/Changelog.txt</c>: on top the block "Unreleased" with the groups New, Changed, Fixed, below it the versions
/// <c>v&lt;x.y.z&gt; (dd.MM.yyyy)</c>, newest first. The output is always CRLF; older versions are only passed through.
/// </summary>
public static class Changelog
{
    /// <summary>First line of the block of the next version.</summary>
    public const string Head = "Unreleased";

    /// <summary>The group names, in the order they are written.</summary>
    public static readonly IReadOnlyList<string> Groups = ["New", "Changed", "Fixed"];

    /// <summary>The block without entries, as it is left behind by a release.</summary>
    public const string EmptyUnreleased = "Unreleased\r\nNew\r\nChanged\r\nFixed\r\n";

    private static readonly Regex VersionHeading = new(@"^v\d+\.\d+\.\d+ \(\d{2}\.\d{2}\.\d{4}\)$", RegexOptions.CultureInvariant);

    /// <summary>The text from the head "Unreleased" up to the first version heading, without trailing blank lines, ending in CRLF.</summary>
    public static string UnreleasedBlock(string fileText)
    {
        var lines = Lines(fileText);
        var end = lines.FindIndex(IsVersionHeading);
        return Join(TrimBlankEnd(end < 0 ? lines : lines.Take(end).ToList()));
    }

    /// <summary>What blocks a release, as texts for the user; empty when all is well.</summary>
    public static IReadOnlyList<string> Problems(string unreleasedBlock, string fileText, AppVersion version)
    {
        var problems = new List<string>();
        var lines = Clean(unreleasedBlock);
        if (lines.Count == 0 || lines[0] != Head)
        {
            problems.Add($"Der Changelog muss mit der Zeile \"{Head}\" beginnen.");
        }

        string? group = null;
        var entries = 0;
        var entryInGroup = false;
        foreach (var line in lines.Skip(lines.Count > 0 && lines[0] == Head ? 1 : 0))
        {
            if (Groups.Contains(line))
            {
                group = line;
                entryInGroup = false;
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("  ", StringComparison.Ordinal))
            {
                if (group is null)
                {
                    problems.Add($"Eintrag außerhalb einer Gruppe: {line.Trim()}");
                }
                else if (line.StartsWith("- ", StringComparison.Ordinal))
                {
                    entries++;
                    entryInGroup = true;
                }
                else if (!entryInGroup)
                {
                    problems.Add($"Eingerückte Zeile ohne Eintrag darüber: {line.Trim()}");
                }
            }
            else
            {
                problems.Add($"Unbekannte Zeile oder Gruppe \"{line}\". Erlaubt sind {string.Join(", ", Groups)} und Einträge mit \"- \".");
            }
        }

        if (entries == 0)
        {
            problems.Add("Der Block \"Unreleased\" hat keinen Eintrag.");
        }

        if (Lines(fileText).Any(line => line.StartsWith($"v{version} (", StringComparison.Ordinal) && IsVersionHeading(line)))
        {
            problems.Add($"Version {version} steht schon im Changelog.");
        }

        return problems;
    }

    /// <summary>The new file: an empty block "Unreleased", then the version with its non-empty groups, then the older versions.</summary>
    public static string Release(string fileText, string unreleasedBlock, AppVersion version, DateOnly date)
    {
        var section = new List<string> { $"v{version} ({date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)})" };
        var byGroup = Groups.ToDictionary(g => g, _ => new List<string>());
        string? group = null;
        foreach (var line in Clean(unreleasedBlock))
        {
            if (Groups.Contains(line))
            {
                group = line;
            }
            else if (group is not null && line != Head)
            {
                byGroup[group].Add(line);
            }
        }

        foreach (var name in Groups.Where(g => byGroup[g].Count > 0))
        {
            section.Add(name);
            section.AddRange(byGroup[name]);
        }

        var lines = Lines(fileText);
        var start = lines.FindIndex(IsVersionHeading);
        var older = start < 0 ? new List<string>() : TrimBlankEnd(lines.Skip(start).ToList());
        var result = new StringBuilder(EmptyUnreleased).Append("\r\n").Append(Join(section));
        if (older.Count > 0)
        {
            result.Append("\r\n").Append(Join(older));
        }

        return result.ToString();
    }

    /// <summary>Groups and entries of one version without the heading, CRLF; empty when the version does not exist.</summary>
    public static string NotesFor(string fileText, AppVersion version)
    {
        var lines = Lines(fileText);
        var start = lines.FindIndex(line => IsVersionHeading(line) && line.StartsWith($"v{version} (", StringComparison.Ordinal));
        if (start < 0)
        {
            return string.Empty;
        }

        var body = lines.Skip(start + 1).TakeWhile(line => !IsVersionHeading(line)).ToList();
        return Join(TrimBlankEnd(body));
    }

    /// <summary>The notes as Markdown for the release page: the groups become headings, with blank lines around them.</summary>
    public static string Markdown(string notes)
    {
        var lines = new List<string>();
        foreach (var line in Clean(notes))
        {
            if (!Groups.Contains(line))
            {
                lines.Add(line);
                continue;
            }

            if (lines.Count > 0)
            {
                lines.Add(string.Empty);
            }

            lines.Add($"### {line}");
            lines.Add(string.Empty);
        }

        return Join(lines);
    }

    private static bool IsVersionHeading(string line) => VersionHeading.IsMatch(line);

    /// <summary>Lines without trailing white space; continuation lines keep their indentation.</summary>
    private static List<string> Lines(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(line => line.TrimEnd(' ', '\t')).ToList();

    /// <summary>The lines of the block without blank lines.</summary>
    private static List<string> Clean(string block) => Lines(block).Where(line => line.Length > 0).ToList();

    private static List<string> TrimBlankEnd(List<string> lines)
    {
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    private static string Join(IEnumerable<string> lines) => string.Concat(lines.Select(line => line + "\r\n"));
}
