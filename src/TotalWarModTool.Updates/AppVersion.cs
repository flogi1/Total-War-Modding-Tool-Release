using System.Globalization;

namespace TotalWarModTool.Updates;

/// <summary>
/// Three part version number (major.minor.patch) for the update comparison. A leading "v" and suffixes like "-beta.1" or "+abc123"
/// (build metadata) are ignored while parsing; pre-releases are not told apart by the number but by the <c>prerelease</c> flag of the
/// GitHub release data.
/// </summary>
public readonly record struct AppVersion(int Major, int Minor, int Patch) : IComparable<AppVersion>
{
    /// <summary>Reads one to four numeric parts; missing parts are zero.</summary>
    public static bool TryParse(string? text, out AppVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var span = text.Trim();
        if (span.StartsWith('v') || span.StartsWith('V'))
        {
            span = span[1..];
        }

        var cut = span.IndexOfAny(['-', '+']);
        if (cut >= 0)
        {
            span = span[..cut];
        }

        var parts = span.Split('.');
        if (parts.Length is < 1 or > 4)
        {
            return false;
        }

        var numbers = new int[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return false;
            }

            // A fourth part (revision, as in assembly versions) is ignored.
            if (i < 3)
            {
                numbers[i] = number;
            }
        }

        version = new AppVersion(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(AppVersion other)
    {
        var major = Major.CompareTo(other.Major);
        if (major != 0)
        {
            return major;
        }

        var minor = Minor.CompareTo(other.Minor);
        return minor != 0 ? minor : Patch.CompareTo(other.Patch);
    }

    /// <summary>Whether <paramref name="left"/> is older.</summary>
    public static bool operator <(AppVersion left, AppVersion right) => left.CompareTo(right) < 0;

    /// <summary>Whether <paramref name="left"/> is newer.</summary>
    public static bool operator >(AppVersion left, AppVersion right) => left.CompareTo(right) > 0;

    /// <summary>Whether <paramref name="left"/> is not newer.</summary>
    public static bool operator <=(AppVersion left, AppVersion right) => left.CompareTo(right) <= 0;

    /// <summary>Whether <paramref name="left"/> is not older.</summary>
    public static bool operator >=(AppVersion left, AppVersion right) => left.CompareTo(right) >= 0;

    /// <summary>"major.minor.patch".</summary>
    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
