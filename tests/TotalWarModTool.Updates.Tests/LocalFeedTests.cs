using System.Text.Json;

namespace TotalWarModTool.Updates.Tests;

public class LocalFeedTests
{
    [Fact]
    public void The_feed_describes_every_file_but_itself()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.File("update-manifest.json"), "{}");
        File.WriteAllText(temp.File("a package.zip"), "hallo");
        File.WriteAllText(temp.File("release.json"), "stale");

        LocalFeed.Write(temp.Path, new AppVersion(0, 2, 0));

        using var feed = JsonDocument.Parse(File.ReadAllBytes(temp.File("release.json")));
        var root = feed.RootElement;
        Assert.Equal("v0.2.0", root.GetProperty("tag_name").GetString());
        Assert.Equal("https://github.com/local-feed/", root.GetProperty("html_url").GetString());
        Assert.False(root.GetProperty("draft").GetBoolean());
        Assert.False(root.GetProperty("prerelease").GetBoolean());
        Assert.Equal(
            [
                ("a package.zip", "https://github.com/local-feed/a%20package.zip", 5L),
                ("update-manifest.json", "https://github.com/local-feed/update-manifest.json", 2L),
            ],
            root.GetProperty("assets").EnumerateArray().Select(asset => (
                asset.GetProperty("name").GetString()!,
                asset.GetProperty("browser_download_url").GetString()!,
                asset.GetProperty("size").GetInt64())));
    }
}
