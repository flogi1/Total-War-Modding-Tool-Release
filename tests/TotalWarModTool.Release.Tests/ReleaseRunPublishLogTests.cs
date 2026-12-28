namespace TotalWarModTool.Release.Tests;

/// <summary>The protocol of publishing on disk: the commands of an unfinished release must not exist in the window only.</summary>
public sealed class ReleaseRunPublishLogTests : ReleaseRunPublishTestBase
{
    private string LogFile => Path.Combine(Output(), "release.log");

    private void FailPush() => _runner.Respond = (_, arguments) => arguments[0] == "push" ? new CommandResult(1, []) : null;

    private void FailPage() =>
        _runner.Respond = (program, arguments) => program == GhPath && arguments[0] == "release" ? new CommandResult(1, []) : null;

    [Fact]
    public async Task Every_line_from_the_start_of_publishing_is_in_the_file()
    {
        var run = await SignedRun();
        Assert.False(File.Exists(LogFile));

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));

        Assert.Equal(_log, File.ReadAllLines(LogFile));
        Assert.Contains(_log, line => line.Contains("umlauts") || line.StartsWith("> git push", StringComparison.Ordinal));
        Assert.DoesNotContain(_log, line => line.Contains("release.log"));
        Assert.DoesNotContain(Assert.Single(Gh).Arguments, argument => argument.Contains("release.log"));
        using var zip = System.IO.Compression.ZipFile.OpenRead(run.Files[0].Path);
        Assert.DoesNotContain(zip.Entries, entry => entry.Name == "release.log");
    }

    // A crash must not take the lines with it.
    [Fact]
    public async Task A_line_is_on_disk_as_soon_as_it_is_in_the_protocol()
    {
        var run = await SignedRun();
        string[]? atThePush = null;
        Before("push", () => atThePush = File.ReadAllLines(LogFile));

        await run.PublishAsync(CancellationToken.None);

        Assert.Contains(atThePush!, line => line.StartsWith("> git push", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_unfinished_push_names_the_file_that_holds_its_commands()
    {
        var run = await SignedRun();
        FailPush();

        Assert.Equal(PublishResult.PushIncomplete, await run.PublishAsync(CancellationToken.None));

        Assert.Contains(LogFile, _log[^1]);
        var written = File.ReadAllLines(LogFile);
        Assert.NotEmpty(Listed());
        Assert.All(Listed(), command => Assert.Contains("  " + command, written));
    }

    [Fact]
    public async Task A_missing_page_names_the_file_and_the_retry_goes_into_it()
    {
        var run = await SignedRun();
        FailPage();

        Assert.Equal(PublishResult.PageMissing, await run.PublishAsync(CancellationToken.None));
        Assert.Contains(LogFile, _log[^1]);

        Assert.False(await run.RetryReleasePageAsync(CancellationToken.None));
        Assert.Contains(LogFile, _log[^1]);

        _runner.Respond = null;
        Assert.True(await run.RetryReleasePageAsync(CancellationToken.None));
        Assert.Contains("Release v0.4.0 veröffentlicht.", File.ReadAllLines(LogFile));
        Assert.Equal(_log, File.ReadAllLines(LogFile));
    }

    [Theory]
    [InlineData(false, PublishResult.Published)]
    [InlineData(true, PublishResult.PushIncomplete)]
    public async Task A_file_that_cannot_be_written_changes_no_result(bool pushFails, PublishResult expected)
    {
        var run = await SignedRun();
        Directory.CreateDirectory(LogFile);
        if (pushFails)
        {
            FailPush();
        }

        Assert.Equal(expected, await run.PublishAsync(CancellationToken.None));

        // Nobody is sent to a file that does not have the lines.
        if (pushFails)
        {
            Assert.Contains("nur hier im Fenster", _log[^1]);
        }
    }
}
