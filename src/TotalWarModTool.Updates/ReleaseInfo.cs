using System.Text.Json;

namespace TotalWarModTool.Updates;

/// <summary>A file of a GitHub release (only files with a GitHub download address).</summary>
public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size);

/// <summary>Latest published version according to the GitHub release.</summary>
public sealed record ReleaseInfo(AppVersion Version, string TagName, string HtmlUrl, IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>Asset with exactly this name (case matters), otherwise <see langword="null"/>.</summary>
    public ReleaseAsset? FindAsset(string name) => Assets.FirstOrDefault(asset => string.Equals(asset.Name, name, StringComparison.Ordinal));
}

/// <summary>Reads the fields an update needs from GitHub's release answer.</summary>
public static class ReleaseParser
{
    /// <summary>
    /// <see langword="null"/> for invalid JSON or text, missing fields, a tag that is no version, and for drafts and pre-releases
    /// (which the user shall not be offered).
    /// </summary>
    public static ReleaseInfo? Parse(byte[] json)
    {
        try
        {
            // An edited feed file may start with a byte order mark, which JsonDocument does not skip in bytes.
            var text = json.AsMemory(json.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0);
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || IsTrue(root, "draft") || IsTrue(root, "prerelease"))
            {
                return null;
            }

            if (!root.TryGetProperty("tag_name", out var tagElement)
                || !root.TryGetProperty("html_url", out var urlElement)
                || tagElement.GetString() is not { } tag
                || urlElement.GetString() is not { } url
                || !AppVersion.TryParse(tag, out var version))
            {
                return null;
            }

            return new ReleaseInfo(version, tag, url, ReadAssets(root));
        }
        // InvalidOperationException: GetString on a value that is no string or no valid Unicode.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Only addresses directly on github.com (https) are accepted; the HttpClient follows redirects later.</summary>
    public static bool IsGitHubUrl(string url) => url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase);

    private static List<ReleaseAsset> ReadAssets(JsonElement root)
    {
        var assets = new List<ReleaseAsset>();
        if (!root.TryGetProperty("assets", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return assets;
        }

        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                && item.TryGetProperty("browser_download_url", out var url) && url.ValueKind == JsonValueKind.String
                && item.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var bytes)
                && IsGitHubUrl(url.GetString()!))
            {
                assets.Add(new ReleaseAsset(name.GetString()!, url.GetString()!, bytes));
            }
        }

        return assets;
    }

    private static bool IsTrue(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
