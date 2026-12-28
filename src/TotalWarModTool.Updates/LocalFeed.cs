using System.Text.Json;

namespace TotalWarModTool.Updates;

/// <summary>A folder that stands in for a GitHub release, to try an update without publishing anything.</summary>
public static class LocalFeed
{
    /// <summary>Start of the download addresses in a local feed. A real github.com address, so that every check runs unchanged.</summary>
    public const string BaseUrl = "https://github.com/local-feed/";

    /// <summary>File name of the release description inside the feed folder.</summary>
    public const string ReleaseFile = "release.json";

    /// <summary>Writes <see cref="ReleaseFile"/> in the shape of GitHub's answer: all other files of the folder as assets.</summary>
    public static void Write(string folder, AppVersion version)
    {
        var assets = Directory.EnumerateFiles(folder)
            .Where(file => !string.Equals(Path.GetFileName(file), ReleaseFile, StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file, StringComparer.Ordinal)
            .Select(file => new
            {
                name = Path.GetFileName(file),
                browser_download_url = BaseUrl + Uri.EscapeDataString(Path.GetFileName(file)),
                size = new FileInfo(file).Length,
            })
            .ToList();
        var release = new { tag_name = "v" + version, html_url = BaseUrl, draft = false, prerelease = false, assets };
        File.WriteAllBytes(Path.Combine(folder, ReleaseFile), JsonSerializer.SerializeToUtf8Bytes(release, new JsonSerializerOptions { WriteIndented = true }));
    }
}
