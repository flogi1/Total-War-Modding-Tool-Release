using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TotalWarModTool.Logging;

/// <summary>
/// Keeps the user name out of the log and of a bug report: known folders of the user become placeholders, however the path is spelled
/// (either or doubled separator, percent encoding, any casing), and the account name in any <c>X:\Users\name\</c> path becomes
/// <c>%USER%</c>.
/// </summary>
public sealed class PathRedactor
{
    private const string Separator = @"(?:\\\\|\\|/)";

    // What may follow a folder for the match to be certain.
    private const string Delimited = @"(?=" + Separator + @"|[""'<>|*?\r\n]|$)";

    // What may follow a folder when nothing delimits it: anything that does not continue a name.
    private const string NotContinued = @"(?![\p{L}\p{N}_~-]|\.[\p{L}\p{N}])";

    private const string AccountInPath =
        @"(?<users>[A-Z]:" + Separator + "Users" + Separator + @")" +
        @"(?!(?:Public|Default)" + Separator + @")" +
        @"[^\\/:*?""<>|\r\n]+(?=" + Separator + @")";

    private readonly Regex _pattern;
    private readonly string[] _placeholders;

    /// <param name="folders">The folders to replace. An empty path and a drive root are ignored.</param>
    public PathRedactor(IEnumerable<RedactedFolder> folders)
    {
        var usable = folders
            .Select(folder => (folder.Placeholder, Segments: folder.Path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries), folder.Path))
            .Where(folder => folder.Segments.Length > 1)
            .OrderByDescending(folder => folder.Path.TrimEnd('\\', '/').Length)
            .ToList();
        _placeholders = usable.Select(folder => folder.Placeholder).ToArray();

        var patterns = usable.Select(folder => FolderPattern(folder.Path, folder.Segments)).ToList();
        // The order matters. A delimited folder is certain. The account name comes before the folders without a delimiter: otherwise
        // the word "Muster" of the foreign account "Max Muster" would stay when the own account is "Max".
        var alternatives = patterns.Select((pattern, i) => $"(?<d{i}>{pattern}){Delimited}")
            .Append(AccountInPath)
            .Concat(patterns.Select((pattern, i) => $"(?<n{i}>{pattern}){NotContinued}"));
        _pattern = new Regex(string.Join('|', alternatives), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }

    public string Redact(string text) => _pattern.Replace(text, Replace);

    private string Replace(Match match)
    {
        var users = match.Groups["users"];
        if (users.Success)
        {
            return users.Value + "%USER%";
        }

        for (var i = 0; i < _placeholders.Length; i++)
        {
            if (match.Groups["d" + i.ToString(CultureInfo.InvariantCulture)].Success
                || match.Groups["n" + i.ToString(CultureInfo.InvariantCulture)].Success)
            {
                return _placeholders[i];
            }
        }

        return match.Value;
    }

    private static string FolderPattern(string path, string[] segments)
    {
        // A network path begins with two separators, which the split removed.
        var lead = path.StartsWith(@"\\", StringComparison.Ordinal) ? $"(?:{Separator}){{1,2}}" : string.Empty;
        return lead + string.Join(Separator, segments.Select(SegmentPattern));
    }

    private static string SegmentPattern(string segment)
    {
        var pattern = new StringBuilder();
        foreach (var rune in segment.EnumerateRunes())
        {
            // Both casings are encoded: ignoring the case does not reach into the bytes of a percent encoding.
            var spellings = new[] { rune, Rune.ToUpperInvariant(rune), Rune.ToLowerInvariant(rune) }
                .Select(Encode)
                .Prepend(Regex.Escape(rune.ToString()))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            pattern.Append("(?:").AppendJoin('|', spellings).Append(')');
        }

        return pattern.ToString();
    }

    private static string Encode(Rune rune)
    {
        Span<byte> bytes = stackalloc byte[4];
        var length = rune.EncodeToUtf8(bytes);
        var encoded = new StringBuilder(length * 3);
        foreach (var value in bytes[..length])
        {
            encoded.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
        }

        return encoded.ToString();
    }
}
