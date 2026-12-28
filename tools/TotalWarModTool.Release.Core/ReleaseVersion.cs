using System.Text.RegularExpressions;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>The version in <c>&lt;Version&gt;</c> of <c>Directory.Build.props</c>: read it, suggest the next, check the input, replace it.</summary>
public static class ReleaseVersion
{
    private static readonly Regex VersionElement = new(@"<Version>\s*(?<v>[^<]+?)\s*</Version>", RegexOptions.CultureInvariant);

    private static readonly Regex Plain = new(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant);

    /// <summary>The version in the text of the file.</summary>
    public static AppVersion Current(string propsText)
    {
        foreach (Match match in VersionElement.Matches(propsText))
        {
            if (AppVersion.TryParse(match.Groups["v"].Value, out var version))
            {
                return version;
            }
        }

        throw new InvalidDataException($"Keine <Version> in {ReleaseProduct.VersionFile} gefunden.");
    }

    /// <summary>The next patch version.</summary>
    public static AppVersion SuggestNext(AppVersion current) => current with { Patch = current.Patch + 1 };

    /// <summary>Null when the input is valid. The input is trimmed; only <c>x.y.z</c>, and except for the test feed newer than the current one.</summary>
    public static string? Problem(string input, AppVersion current, bool localFeed, out AppVersion version)
    {
        version = default;
        var text = input.Trim();
        if (!Plain.IsMatch(text) || !AppVersion.TryParse(text, out version))
        {
            return "Version im Format x.y.z angeben.";
        }

        return !localFeed && version <= current ? $"Version muss größer als {current} sein." : null;
    }

    /// <summary>Replaces exactly <c>&lt;Version&gt;current&lt;/Version&gt;</c>; everything else stays.</summary>
    public static string WithVersion(string propsText, AppVersion current, AppVersion next)
    {
        var old = $"<Version>{current}</Version>";
        if (!propsText.Contains(old, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{old} nicht in {ReleaseProduct.VersionFile} gefunden.");
        }

        return propsText.Replace(old, $"<Version>{next}</Version>", StringComparison.Ordinal);
    }
}
