using System.Text;
using System.Text.RegularExpressions;

namespace TotalWarModTool.Launch;

public sealed record UsedMods(IReadOnlyList<string> WorkingDirectories, IReadOnlyList<string> ModNames);

/// <summary>Parser and writer for the used_mods.txt format the game reads from its install folder.</summary>
public static partial class UsedModsFile
{
    // add_working_directory "path"; / mod "name.pack"; (the semicolon is optional, anything after the closing quote is ignored)
    [GeneratedRegex("^(add_working_directory|mod)\\s+\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex LinePattern();

    /// <summary>Parses lines like add_working_directory "path"; and mod "name.pack"; in file order. Unknown lines are ignored.</summary>
    public static UsedMods Parse(string text)
    {
        var directories = new List<string>();
        var mods = new List<string>();
        foreach (var rawLine in text.Split('\n'))
        {
            var match = LinePattern().Match(rawLine.Trim());
            if (!match.Success)
            {
                continue;
            }

            var value = match.Groups[2].Value;
            if (value.Length == 0)
            {
                continue;
            }

            (match.Groups[1].Value == "mod" ? mods : directories).Add(value);
        }

        return new UsedMods(directories, mods);
    }

    /// <summary>
    /// Writes the lines Parse reads: all working directories first, then all mods, each line ending in a newline.
    /// Throws ArgumentException for a mod name CheckModName rejects, or a directory that is empty or contains a quote or a control character.
    /// </summary>
    public static string Format(UsedMods mods)
    {
        var builder = new StringBuilder();
        foreach (var directory in mods.WorkingDirectories)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("A working directory must not be empty.", nameof(mods));
            }

            if (directory.Contains('"') || directory.Any(char.IsControl))
            {
                throw new ArgumentException("A working directory must not contain a quote or a control character: " + directory, nameof(mods));
            }

            builder.Append("add_working_directory \"").Append(directory).Append("\";\n");
        }

        foreach (var name in mods.ModNames)
        {
            if (CheckModName(name) is { } problem)
            {
                throw new ArgumentException($"Invalid mod name \"{name}\": {problem}", nameof(mods));
            }

            builder.Append("mod \"").Append(name).Append("\";\n");
        }

        return builder.ToString();
    }

    /// <summary>Returns null for a name that can be written and found again, otherwise the reason it cannot.</summary>
    public static string? CheckModName(string name)
    {
        if (name.Length == 0)
        {
            return "The name is empty.";
        }

        if (name.IndexOfAny(['/', '\\']) >= 0)
        {
            return "The name must not contain a path separator.";
        }

        if (name.Contains("..", StringComparison.Ordinal))
        {
            return "The name must not contain \"..\".";
        }

        if (name.Contains('"'))
        {
            return "The name must not contain a quote.";
        }

        if (name.Any(char.IsControl))
        {
            return "The name must not contain a control character such as a line break.";
        }

        return null;
    }
}
