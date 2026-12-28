using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

public sealed class ReleasePathsTests : IDisposable
{
    private static readonly DateTime Built = new(2026, 9, 26, 12, 0, 0, DateTimeKind.Utc);

    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Find_root_walks_up()
    {
        var tool = Directory.CreateDirectory(_temp.File("release-tool")).FullName;
        Assert.Null(ReleasePaths.FindRoot(tool));

        File.WriteAllText(_temp.File("TotalWarModTool.slnx"), "<Solution />");

        Assert.Equal(_temp.Path, ReleasePaths.FindRoot(tool));
    }

    [Fact]
    public void Paths_are_below_the_root()
    {
        var paths = new ReleasePaths(_temp.Path);
        var version = new AppVersion(0, 2, 0);

        Assert.Equal(Path.Combine(_temp.Path, "Directory.Build.props"), paths.VersionFile);
        Assert.Equal(Path.Combine(_temp.Path, "Readme", "Changelog.txt"), paths.Changelog);
        Assert.Equal("Readme/Changelog.txt", ReleasePaths.ChangelogRelative);
        Assert.Equal(Path.Combine(_temp.Path, "release-output", "0.2.0"), paths.OutputFor(version, localFeed: false));
        Assert.Equal(Path.Combine(_temp.Path, "release-output", "0.2.0", "build"), paths.BuildFolderFor(version, localFeed: false));
        Assert.Equal(Path.Combine(_temp.Path, "release-output", "0.2.0", "app"), paths.AppFolderFor(version, localFeed: false));
    }

    [Fact]
    public void Feed_and_release_output_never_share_a_folder()
    {
        var paths = new ReleasePaths(_temp.Path);
        var version = new AppVersion(0, 2, 0);
        var release = paths.OutputFor(version, localFeed: false) + Path.DirectorySeparatorChar;
        var feed = paths.OutputFor(version, localFeed: true) + Path.DirectorySeparatorChar;

        Assert.Equal(Path.Combine(_temp.Path, "release-output", "0.2.0-feed") + Path.DirectorySeparatorChar, feed);
        Assert.False(feed.StartsWith(release, StringComparison.OrdinalIgnoreCase));
        Assert.False(release.StartsWith(feed, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Path.Combine(feed, "build"), paths.BuildFolderFor(version, localFeed: true));
        Assert.Equal(Path.Combine(feed, "app"), paths.AppFolderFor(version, localFeed: true));
    }

    [Fact]
    public void The_key_file_is_in_its_own_roaming_folder()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TotalWarModTool-Release", "release-key.p8");

        Assert.Equal(expected, ReleaseProduct.KeyFile);
    }

    [Fact]
    public void Tool_sources_newer_than_ignores_bin_and_obj()
    {
        Source(Built, "tools", "TotalWarModTool.Release", "A.cs");
        Source(Built.AddHours(1), "tools", "TotalWarModTool.Release", "bin", "X.cs");
        Source(Built.AddHours(1), "tools", "TotalWarModTool.Release.Core", "obj", "Y.cs");
        var paths = new ReleasePaths(_temp.Path);

        Assert.Null(paths.NewerToolSource(Built.AddMinutes(1)));
        Assert.Equal("tools/TotalWarModTool.Release/A.cs", paths.NewerToolSource(Built.AddMinutes(-1)));
    }

    [Theory]
    [InlineData("tools", "TotalWarModTool.Release.Core", "A.cs")]
    [InlineData("src", "TotalWarModTool.Updates", "UpdateProduct.cs")]
    [InlineData("src", "TotalWarModTool.Storage", "TotalWarModTool.Storage.csproj")]
    [InlineData("src", "TotalWarModTool.Logging", "FileLog.cs")]
    [InlineData("src", "TotalWarModTool.Operations", "OperationProgress.cs")]
    public void A_newer_source_of_the_updates_library_makes_the_tool_stale(string top, string project, string file)
    {
        Source(Built.AddHours(1), top, project, file);

        Assert.Equal($"{top}/{project}/{file}", new ReleasePaths(_temp.Path).NewerToolSource(Built));
    }

    [Theory]
    [InlineData("tools", "TotalWarModTool.ReleaseSigner")]
    [InlineData("src", "TotalWarModTool.App")]
    public void Sources_that_are_not_part_of_the_tool_are_ignored(string top, string project)
    {
        Source(Built.AddHours(1), top, project, "Program.cs");

        Assert.Null(new ReleasePaths(_temp.Path).NewerToolSource(Built));
    }

    [Theory]
    [InlineData("bin")]
    [InlineData("obj")]
    public void A_repository_below_a_folder_named_like_build_output_is_still_watched(string above)
    {
        Source(Built.AddHours(1), above, "repo", "tools", "TotalWarModTool.Release", "A.cs");

        Assert.NotNull(new ReleasePaths(Path.Combine(_temp.Path, above, "repo")).NewerToolSource(Built));
    }

    private void Source(DateTime written, params string[] parts)
    {
        var file = Path.Combine([_temp.Path, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "// source");
        File.SetLastWriteTimeUtc(file, written);
    }
}
