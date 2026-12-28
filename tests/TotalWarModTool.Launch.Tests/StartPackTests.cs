using System.Security.Cryptography;
using System.Text;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.PackFiles;

namespace TotalWarModTool.Launch.Tests;

public sealed class StartPackTests
{
    private static readonly DateTimeOffset BuildTime = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    private static readonly LaunchProfile Wh3Launch = new(
        "Warhammer3.exe",
        ";",
        "script/enable_console_logging",
        ["movies/epilepsy_warning/epilepsy_warning_en.ca_vp8", "movies/gam_int.ca_vp8"]);

    private static byte[] Read(PackIndex index, string path) =>
        PackReader.ReadEntry(index, index.Find(path)!, CancellationToken.None).Bytes!;

    [Fact]
    public void EmptyMovie_has_595_bytes_and_starts_with_CAMV()
    {
        var movie = StartPack.EmptyMovie();

        Assert.Equal(StartPack.EmptyMovieLength, movie.Length);
        Assert.Equal(595, movie.Length);
        Assert.Equal("CAMV", Encoding.ASCII.GetString(movie, 0, 4));
        Assert.Equal("1D7B8C23B63552D82BF90B6EE3855DB1DF8D695A807250A4D98CA3519BDD0B53", Convert.ToHexString(SHA256.HashData(movie)));
    }

    [Fact]
    public void EmptyMovie_returns_a_copy()
    {
        var first = StartPack.EmptyMovie();
        first[0] = 0;

        Assert.Equal((byte)'C', StartPack.EmptyMovie()[0]);
    }

    [Fact]
    public void Write_with_both_options_contains_logging_file_and_movies()
    {
        using var dir = new TempDir();

        var result = StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(true, true), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.Written, result.Outcome);
        Assert.Equal(dir.File(LaunchPlanner.StartPackFileName), result.Path);
        var index = PackReader.ReadIndex(result.Path!).Index!;
        Assert.Empty(index.Dependencies);
        // The reader reports pack paths with '/', although the writer stores them with '\'.
        Assert.Equal(
            ["movies/epilepsy_warning/epilepsy_warning_en.ca_vp8", "movies/gam_int.ca_vp8", "script/enable_console_logging"],
            index.Entries.Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.Single(Read(index, "script/enable_console_logging"));
        Assert.Equal(StartPack.EmptyMovie(), Read(index, "movies/gam_int.ca_vp8"));
        Assert.Equal(StartPack.EmptyMovie(), Read(index, "movies/epilepsy_warning/epilepsy_warning_en.ca_vp8"));
    }

    [Fact]
    public void Write_with_logging_only_has_one_entry()
    {
        using var dir = new TempDir();

        var result = StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(true, false), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.Written, result.Outcome);
        var index = PackReader.ReadIndex(result.Path!).Index!;
        Assert.Equal(["script/enable_console_logging"], index.Entries.Select(e => e.Path));
        Assert.Equal(new byte[] { 0 }, Read(index, "script/enable_console_logging"));
    }

    [Fact]
    public void Write_with_movies_only_has_the_movies()
    {
        using var dir = new TempDir();

        var result = StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(false, true), BuildTime, CancellationToken.None);

        var index = PackReader.ReadIndex(result.Path!).Index!;
        Assert.Equal(2, index.Entries.Count);
        Assert.Null(index.Find("script/enable_console_logging"));
    }

    [Fact]
    public void Write_with_logging_but_no_console_file_and_no_movies_writes_an_empty_pack()
    {
        using var dir = new TempDir();
        var profile = Wh3Launch with { ConsoleLoggingFile = null };

        var result = StartPack.Write(dir.Path, profile, new LaunchOptions(true, false), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.Written, result.Outcome);
        Assert.Empty(PackReader.ReadIndex(result.Path!).Index!.Entries);
    }

    [Fact]
    public void Write_creates_the_folder()
    {
        using var dir = new TempDir();
        var folder = dir.File(@"a\b");

        var result = StartPack.Write(folder, Wh3Launch, new LaunchOptions(true, false), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.Written, result.Outcome);
        Assert.True(File.Exists(Path.Combine(folder, LaunchPlanner.StartPackFileName)));
    }

    [Fact]
    public void Write_replaces_an_existing_pack()
    {
        using var dir = new TempDir();
        StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(true, true), BuildTime, CancellationToken.None);

        var result = StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(true, false), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.Written, result.Outcome);
        Assert.Single(PackReader.ReadIndex(result.Path!).Index!.Entries);
    }

    [Fact]
    public void Write_without_options_removes_an_old_pack_and_reports_Removed()
    {
        using var dir = new TempDir();
        var written = StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(true, true), BuildTime, CancellationToken.None);
        Assert.True(File.Exists(written.Path));

        var result = StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(false, false), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.Removed, result.Outcome);
        Assert.False(File.Exists(written.Path));
    }

    [Fact]
    public void Write_without_options_reports_Removed_when_there_was_no_pack()
    {
        using var dir = new TempDir();

        var result = StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(false, false), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.Removed, result.Outcome);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void Write_without_options_on_a_missing_folder_reports_Removed()
    {
        using var dir = new TempDir();
        var missing = dir.File("not-created-yet");

        var result = StartPack.Write(missing, Wh3Launch, new LaunchOptions(false, false), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.Removed, result.Outcome);
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void Write_leaves_no_temp_file_behind()
    {
        using var dir = new TempDir();

        StartPack.Write(dir.Path, Wh3Launch, new LaunchOptions(true, true), BuildTime, CancellationToken.None);

        Assert.Equal([LaunchPlanner.StartPackFileName], Directory.GetFileSystemEntries(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void Write_into_an_unwritable_folder_reports_WriteFailed()
    {
        using var dir = new TempDir();
        var notAFolder = dir.File("file.txt");
        File.WriteAllText(notAFolder, "x");

        var result = StartPack.Write(notAFolder, Wh3Launch, new LaunchOptions(true, true), BuildTime, CancellationToken.None);

        Assert.Equal(StartPackOutcome.WriteFailed, result.Outcome);
        Assert.Null(result.Path);
        Assert.False(string.IsNullOrEmpty(result.Detail));
    }
}
