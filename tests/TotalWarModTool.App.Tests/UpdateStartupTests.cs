using TotalWarModTool.Updates;

namespace TotalWarModTool.App.Tests;

public sealed class UpdateStartupTests : IDisposable
{
    private static readonly AppVersion Installed = new(0, 1, 0);
    private static readonly AppVersion Newer = new(0, 2, 0);

    private readonly TempDir _temp = new();
    private readonly FakeAppLog _log = new();
    private readonly UpdatePaths _paths;

    public UpdateStartupTests() => _paths = new UpdatePaths(_temp.File("updates"), _temp.File("program"));

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("--update-applied", false, true)]
    [InlineData("--update-applied", true, false)]
    [InlineData("--update-failed", false, false)]
    [InlineData("--update-cancelled", false, false)]
    [InlineData(null, false, false)]
    public void Only_an_applied_update_writes_the_start_signal(string? argument, bool skipMarker, bool written)
    {
        var startup = Startup(argument, skipMarker);

        startup.WindowShown();

        Assert.Equal(written, UpdateStartMarker.IsFrom(_paths, Newer, Environment.ProcessId));
        Assert.Equal(written, File.Exists(_paths.StartMarker(Newer)));
        Assert.Empty(_log.Warnings);
        Assert.Empty(_log.Errors);
    }

    [Fact] public void A_start_signal_that_cannot_be_written_is_only_logged()
    {
        Directory.CreateDirectory(_paths.StartMarker(Newer));
        UpdateAttempt.Write(_paths, Newer);

        Startup("--update-applied").WindowShown();

        Assert.Single(_log.Warnings);
        Assert.False(File.Exists(_paths.AttemptFile(Newer)));
    }

    [Theory]
    [InlineData("--update-applied")]
    [InlineData("--update-failed")]
    [InlineData("--update-cancelled")]
    public void Every_update_start_removes_the_attempt_file(string argument)
    {
        UpdateAttempt.Write(_paths, Newer);
        var startup = Startup(argument);

        startup.WindowShown();

        Assert.False(File.Exists(_paths.AttemptFile(Newer)));
        Assert.Null(startup.Unfinished);
    }

    [Fact] public void A_normal_start_reports_an_unfinished_attempt_once()
    {
        UpdateAttempt.Write(_paths, Newer);
        var first = Startup(null);

        first.WindowShown();

        Assert.Equal(Newer, first.Unfinished);
        Assert.Contains("0.2.0", Assert.Single(_log.Warnings));
        first.UnfinishedReported();
        var second = Startup(null);
        second.WindowShown();
        Assert.Null(second.Unfinished);
        Assert.Single(_log.Warnings);
    }

    [Fact] public async Task Only_a_normal_start_cleans_up()
    {
        var old = Directory.CreateDirectory(_paths.VersionFolder(Installed)).FullName;

        foreach (var argument in new[] { "--update-applied", "--update-failed", "--update-cancelled" })
        {
            var update = Startup(argument);
            update.WindowShown();
            await update.CleanUpAsync();
            Assert.True(Directory.Exists(old));
        }

        var normal = Startup(null);
        normal.WindowShown();
        await normal.CleanUpAsync();
        Assert.False(Directory.Exists(old));
    }

    [Fact] public async Task The_clean_up_waits_until_the_unfinished_attempt_was_looked_for()
    {
        var old = Directory.CreateDirectory(_paths.VersionFolder(Installed)).FullName;
        UpdateAttempt.Write(_paths, Newer);
        var startup = Startup(null);

        var cleanUp = startup.CleanUpAsync();

        Assert.False(cleanUp.IsCompleted);
        Assert.True(Directory.Exists(old));
        startup.WindowShown();
        await cleanUp;
        Assert.Equal(Newer, startup.Unfinished);
        Assert.False(Directory.Exists(old));
    }

    private UpdateStartup Startup(string? argument, bool skipMarker = false)
    {
        var info = UpdateStartArguments.Parse(argument is null ? [] : [argument, Newer.ToString()]);
        return new UpdateStartup(_paths, Installed, info, new FakeProcessControl(), _log, skipMarker);
    }
}
