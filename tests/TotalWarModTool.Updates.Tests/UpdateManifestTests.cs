using System.Text;

namespace TotalWarModTool.Updates.Tests;

public class UpdateManifestTests
{
    private const string Zip = "TotalWarModTool-1.2.0-win-x64.zip";
    private const string Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void Parse_and_ToJson_give_the_same_content()
    {
        var json = $$"""{"version":"1.2.0","asset":"{{Zip}}","sha256":"{{Sha.ToUpperInvariant()}}","size":100,"minApplyProtocol":1}""";

        var manifest = UpdateManifest.Parse(Encoding.UTF8.GetBytes(json));

        Assert.Equal(new UpdateManifest(new AppVersion(1, 2, 0), Zip, Sha, 100, 1), manifest);
        Assert.Equal(manifest, UpdateManifest.Parse(manifest!.ToJson()));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData($$"""{"asset":"a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"new","asset":"a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":2,"asset":"a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"../a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"sub\\a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.exe","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":".zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData("""{"version":"1.2.0","asset":"a.zip","size":1,"minApplyProtocol":1}""")]
    [InlineData("""{"version":"1.2.0","asset":"a.zip","sha256":"xyz","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","size":0,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","size":"1","minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","size":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":0}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":"1"}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"\ud800.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1,"test":"yes"}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1,"test":1}""")]
    [InlineData($$"""{"version":"1.2.0","asset":"a.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1,"test":null}""")]
    public void Parse_rejects_unusable_manifests(string json)
    {
        Assert.Null(UpdateManifest.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Parse_rejects_bytes_that_are_no_text()
    {
        var json = Encoding.UTF8.GetBytes($$"""{"version":"1.2.0","asset":"?.zip","sha256":"{{Sha}}","size":1,"minApplyProtocol":1}""");
        json[Array.IndexOf(json, (byte)'?')] = 0xFF;

        Assert.Null(UpdateManifest.Parse(json));
    }

    [Fact]
    public void A_test_package_is_marked_and_a_release_is_not()
    {
        var release = new UpdateManifest(new AppVersion(1, 2, 0), Zip, Sha, 100, 1);
        var test = release with { Test = true };

        Assert.Equal(test, UpdateManifest.Parse(test.ToJson()));
        Assert.DoesNotContain("\"test\"", Encoding.UTF8.GetString(release.ToJson()));
        Assert.False(UpdateManifest.Parse(release.ToJson())!.Test);
    }

    [Fact]
    public void A_test_mark_that_says_false_means_a_release()
    {
        var json = $$"""{"version":"1.2.0","asset":"{{Zip}}","sha256":"{{Sha}}","size":100,"minApplyProtocol":1,"test":false}""";

        Assert.Equal(new UpdateManifest(new AppVersion(1, 2, 0), Zip, Sha, 100, 1), UpdateManifest.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Create_computes_hash_and_size_of_the_zip()
    {
        using var temp = new TempDir();
        var zip = temp.File(Zip);
        File.WriteAllText(zip, "hallo");

        var manifest = UpdateManifest.Create(zip, new AppVersion(1, 2, 0));

        Assert.Equal(new AppVersion(1, 2, 0), manifest.Version);
        Assert.Equal(Zip, manifest.Asset);
        Assert.Equal(5, manifest.Size);
        Assert.Equal("d3751d33f9cd5049c4af2b462735457e4d3baf130bcbb87f389e349fbaeb20b9", manifest.Sha256);
        Assert.Equal(UpdateManifest.SupportedApplyProtocol, manifest.MinApplyProtocol);
    }

    [Theory]
    // test package, version, minimum protocol, asset, size, expected
    [InlineData(true, "1.2.0", 1, Zip, 100, UpdateProblem.TestPackage)]
    [InlineData(false, "1.3.0", 1, Zip, 100, UpdateProblem.VersionMismatch)]
    [InlineData(false, "1.0.0", 1, Zip, 100, UpdateProblem.NotNewer)]
    [InlineData(false, "1.2.0", 2, Zip, 100, UpdateProblem.ProtocolTooNew)]
    [InlineData(false, "1.2.0", 1, "other.zip", 100, UpdateProblem.AssetMissing)]
    [InlineData(false, "1.2.0", 1, Zip, 101, UpdateProblem.SizeMismatch)]
    [InlineData(false, "1.2.0", 2, "other.zip", 100, UpdateProblem.ProtocolTooNew)]
    [InlineData(false, "1.2.0", 1, Zip, 100, UpdateProblem.None)]
    public void Check_names_the_first_broken_rule(bool test, string version, int protocol, string asset, long size, UpdateProblem expected)
    {
        Assert.True(AppVersion.TryParse(version, out var parsed));
        // "1.0.0" is the installed version: its release carries the same tag, so that only the order of the versions is wrong.
        var released = expected == UpdateProblem.NotNewer ? parsed : new AppVersion(1, 2, 0);
        var manifest = new UpdateManifest(parsed, asset, Sha, size, protocol, test);

        Assert.Equal(expected, manifest.Check(Release(released), new AppVersion(1, 0, 0), allowTestPackage: false));
    }

    [Fact]
    public void A_test_package_is_refused_unless_allowed()
    {
        var version = new AppVersion(1, 2, 0);
        var manifest = new UpdateManifest(version, Zip, Sha, 100, 1, Test: true);

        Assert.Equal(UpdateProblem.TestPackage, manifest.Check(Release(version), new AppVersion(1, 0, 0), allowTestPackage: false));
        Assert.Equal(UpdateProblem.None, manifest.Check(Release(version), new AppVersion(1, 0, 0), allowTestPackage: true));
    }

    private static ReleaseInfo Release(AppVersion version) =>
        new(version, "v" + version, "https://github.com/o/r", [new ReleaseAsset(Zip, "https://github.com/o/r/" + Zip, 100)]);
}
