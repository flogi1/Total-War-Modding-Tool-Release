using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

public class ReleaseVersionTests
{
    private const string Props = "<Project>\r\n  <PropertyGroup>\r\n    <Version>0.3.0</Version>\r\n    <Nullable>enable</Nullable>\r\n  </PropertyGroup>\r\n</Project>\r\n";

    private static readonly AppVersion Current = new(0, 3, 0);

    [Fact]
    public void Current_and_suggest_next()
    {
        Assert.Equal(Current, ReleaseVersion.Current(Props));
        Assert.Equal(new AppVersion(0, 3, 1), ReleaseVersion.SuggestNext(Current));
        Assert.Contains("Directory.Build.props", Assert.Throws<InvalidDataException>(() => ReleaseVersion.Current("<Project />")).Message);
    }

    [Fact]
    public void Version_input_is_trimmed_and_rejects_prefix()
    {
        Assert.Null(ReleaseVersion.Problem(" 0.4.0 ", Current, localFeed: false, out var version));
        Assert.Equal(new AppVersion(0, 4, 0), version);

        foreach (var bad in new[] { "v0.4.0", "0.4", "0.4.0-beta", string.Empty })
        {
            Assert.Contains("x.y.z", ReleaseVersion.Problem(bad, Current, localFeed: false, out _));
        }

        Assert.Contains("größer", ReleaseVersion.Problem("0.3.0", Current, localFeed: false, out _));
        Assert.Null(ReleaseVersion.Problem("0.3.0", Current, localFeed: true, out _));
    }

    [Fact]
    public void With_version_replaces_only_the_version_and_keeps_the_rest()
    {
        var updated = ReleaseVersion.WithVersion(Props, Current, new AppVersion(0, 4, 0));

        Assert.Equal(Props.Replace("<Version>0.3.0</Version>", "<Version>0.4.0</Version>"), updated);
        Assert.Throws<InvalidDataException>(() => ReleaseVersion.WithVersion(Props, new AppVersion(0, 2, 0), new AppVersion(0, 4, 0)));
    }

    [Fact]
    public void The_version_of_the_real_props_file_is_found()
    {
        var text = File.ReadAllText(new ReleasePaths(RepoRoot.Find()).VersionFile);

        // No fixed number: the release run raises the version and then runs this test.
        var current = ReleaseVersion.Current(text);
        var next = ReleaseVersion.SuggestNext(current);

        Assert.Equal(text.Replace($"<Version>{current}</Version>", $"<Version>{next}</Version>"), ReleaseVersion.WithVersion(text, current, next));
    }
}
