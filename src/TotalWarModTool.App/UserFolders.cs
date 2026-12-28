using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using TotalWarModTool.Logging;

namespace TotalWarModTool.App;

/// <summary>The folders of the user that <see cref="PathRedactor"/> hides, each also in its 8.3 short form where Windows names one.</summary>
internal static class UserFolders
{
    /// <summary>Never throws: this runs before there is a log or a crash dialog.</summary>
    public static IReadOnlyList<RedactedFolder> Find() => Build(
        [
            new(Special(Environment.SpecialFolder.UserProfile), "%USERPROFILE%"),
            new(Special(Environment.SpecialFolder.ApplicationData), "%APPDATA%"),
            new(Special(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%"),
            new(TempPath(), "%TEMP%"),
        ],
        ShortPath);

    /// <param name="shortPath">The short form of an existing folder, or null when there is none.</param>
    internal static IReadOnlyList<RedactedFolder> Build(IEnumerable<RedactedFolder> folders, Func<string, string?> shortPath)
    {
        var result = new List<RedactedFolder>();
        foreach (var folder in folders.Where(folder => folder.Path.Length > 0))
        {
            result.Add(folder);
            try
            {
                if (shortPath(folder.Path) is { Length: > 0 } shortForm && !shortForm.Equals(folder.Path, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(folder with { Path = shortForm });
                }
            }
            catch (Exception)
            {
                // No log exists yet. Without the short form the long one still counts.
            }
        }

        return result;
    }

    private static string Special(Environment.SpecialFolder folder)
    {
        try
        {
            return Environment.GetFolderPath(folder);
        }
        catch (Exception)
        {
            return string.Empty;                    // no log exists yet; an empty folder is left out
        }
    }

    private static string TempPath()
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        }
        catch (Exception)
        {
            return string.Empty;                    // no log exists yet; an empty folder is left out
        }
    }

    // The first call asks for the length, the second for the text. 0 means there is no such folder.
    private static string? ShortPath(string path)
    {
        var length = GetShortPathName(path, null, 0);
        if (length == 0)
        {
            return null;
        }

        var buffer = new StringBuilder((int)length);
        var written = GetShortPathName(path, buffer, length);
        return written > 0 && written < length ? buffer.ToString() : null;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathName(string longPath, StringBuilder? shortPath, uint bufferLength);
}
