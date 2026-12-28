using System.Text;

namespace TotalWarModTool.Updates.Tests;

public class ReleaseParserTests
{
    private const string AssetsJson = """
        {"tag_name":"v1.2.0","html_url":"https://github.com/o/r/releases/tag/v1.2.0","assets":[
          {"name":"TotalWarModTool-1.2.0-win-x64.zip","browser_download_url":"https://github.com/o/r/releases/download/v1.2.0/TotalWarModTool-1.2.0-win-x64.zip","size":1234},
          {"name":"update-manifest.json","browser_download_url":"https://github.com/o/r/releases/download/v1.2.0/update-manifest.json","size":200},
          {"name":"foreign.zip","browser_download_url":"https://evil.example/foreign.zip","size":5},
          {"name":"no-size.zip","browser_download_url":"https://github.com/o/r/x.zip"},
          {"name":"wrong.zip","browser_download_url":"https://github.com.evil.example/x.zip","size":5}
        ]}
        """;

    private static ReleaseInfo? Parse(string json) => ReleaseParser.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Parse_reads_tag_and_url()
    {
        var release = Parse("""{"tag_name":"v1.2.0","html_url":"https://github.com/o/r/releases/tag/v1.2.0","draft":false,"prerelease":false}""");

        Assert.NotNull(release);
        Assert.Equal(new AppVersion(1, 2, 0), release.Version);
        Assert.Equal("v1.2.0", release.TagName);
        Assert.Equal("https://github.com/o/r/releases/tag/v1.2.0", release.HtmlUrl);
        Assert.Empty(release.Assets);
    }

    [Theory]
    [InlineData("""{"tag_name":"v1.2.0","html_url":"u","prerelease":true}""")]
    [InlineData("""{"tag_name":"v1.2.0","html_url":"u","draft":true}""")]
    [InlineData("""{"html_url":"u"}""")]
    [InlineData("""{"tag_name":"v1.2.0"}""")]
    [InlineData("""{"tag_name":"nightly","html_url":"u"}""")]
    [InlineData("""{"tag_name":null,"html_url":"u"}""")]
    [InlineData("""{"tag_name":12,"html_url":"u"}""")]
    [InlineData("""[1,2]""")]
    [InlineData("no json")]
    public void Parse_returns_null_for_unusable_data(string json)
    {
        Assert.Null(Parse(json));
    }

    [Theory]
    [InlineData("""{"tag_name":"?","html_url":"u"}""")]
    [InlineData("""{"tag_name":"v1.2.0","html_url":"?"}""")]
    [InlineData("""{"tag_name":"v1.2.0","html_url":"u","assets":[{"name":"?","browser_download_url":"https://github.com/o/r/x","size":1}]}""")]
    [InlineData("""{"tag_name":"v1.2.0","html_url":"u","assets":[{"name":"a","browser_download_url":"?","size":1}]}""")]
    public void Invalid_unicode_in_the_answer_is_unreadable(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        bytes[Array.IndexOf(bytes, (byte)'?')] = 0xFF;

        Assert.Null(ReleaseParser.Parse(bytes));
        Assert.Null(Parse(json.Replace("?", "\\ud800")));
    }

    [Fact]
    public void Parse_accepts_a_byte_order_mark()
    {
        byte[] json = [0xEF, 0xBB, 0xBF, .. """{"tag_name":"v1.2.0","html_url":"u"}"""u8];

        Assert.NotNull(ReleaseParser.Parse(json));
    }

    [Fact]
    public void Parse_reads_only_valid_GitHub_assets()
    {
        var release = Parse(AssetsJson)!;

        Assert.Equal(["TotalWarModTool-1.2.0-win-x64.zip", "update-manifest.json"], release.Assets.Select(asset => asset.Name));
        var zip = release.FindAsset("TotalWarModTool-1.2.0-win-x64.zip")!;
        Assert.Equal(1234, zip.Size);
        Assert.StartsWith("https://github.com/o/r/releases/download/", zip.DownloadUrl);
        Assert.Null(release.FindAsset("foreign.zip"));
        Assert.Null(release.FindAsset("Update-Manifest.json"));
    }

    [Theory]
    [InlineData("https://github.com/o/r/x.zip", true)]
    [InlineData("HTTPS://GITHUB.COM/o/r/x.zip", true)]
    [InlineData("http://github.com/o/r/x.zip", false)]
    [InlineData("https://github.com.evil.example/x.zip", false)]
    [InlineData("https://objects.githubusercontent.com/x.zip", false)]
    public void IsGitHubUrl_checks_scheme_and_host(string url, bool expected)
    {
        Assert.Equal(expected, ReleaseParser.IsGitHubUrl(url));
    }
}
