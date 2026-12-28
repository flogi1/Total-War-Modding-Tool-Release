namespace TotalWarModTool.Release.Tests;

public sealed class GhLocatorTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Gh_is_searched_on_the_path_then_in_program_files_then_in_the_paradox_tool()
    {
        var onPath = Touch("onpath", "gh.exe");
        var installed = Touch("pf", "GitHub CLI", "gh.exe");
        var downloaded = Touch("roaming", "ParadoxModTool", "tools", "gh", "bin", "gh.exe");

        // All three places are always passed: a missing argument would search the real machine.
        var path = string.Join(Path.PathSeparator, "bad\0entry", _temp.File("empty"), "\"" + Path.GetDirectoryName(onPath) + "\"");

        Assert.Equal(onPath, GhLocator.Find(path, _temp.File("pf"), _temp.File("roaming")));
        Assert.Equal(installed, GhLocator.Find(string.Empty, _temp.File("pf"), _temp.File("roaming")));
        Assert.Equal(downloaded, GhLocator.Find(string.Empty, _temp.File("none"), _temp.File("roaming")));
        Assert.Null(GhLocator.Find(string.Empty, _temp.File("none"), _temp.File("none")));
    }

    [Fact]
    public void Path_entries_that_are_not_fully_qualified_are_skipped()
    {
        var file = Touch("relative", "gh.exe");

        // Relative to the current folder, where the file would be found; an empty quoted entry means the current folder itself.
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, Path.GetDirectoryName(file)!);
        Assert.True(File.Exists(Path.Combine(relative, "gh.exe")));
        var path = string.Join(Path.PathSeparator, "\"\"", relative);

        Assert.Null(GhLocator.Find(path, _temp.File("none"), _temp.File("none")));
    }

    private string Touch(params string[] parts)
    {
        var file = Path.Combine([_temp.Path, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Empty);
        return file;
    }
}
