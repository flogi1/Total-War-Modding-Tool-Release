namespace TotalWarModTool.Release.Tests;

/// <summary>Publishing only what was built: what changes meanwhile stops it.</summary>
public sealed class ReleaseRunPublishGuardTests : ReleaseRunPublishTestBase
{
    private void CommitSource()
    {
        _repo.Write("src/A.cs", "// changed\n");
        _repo.Git("commit", "-q", "-m", "more", "--", "src/A.cs");
    }

    private void AssertHeldBack(PublishResult result)
    {
        Assert.Equal(PublishResult.PushIncomplete, result);
        Assert.Empty(Refs(Bare));
        Assert.Empty(Pushes);
        Assert.Empty(Listed());
        Assert.Contains(_log, line => line.StartsWith("FEHLER: ", StringComparison.Ordinal) && line.Contains("Nicht pushen"));
        Assert.Contains((ReleaseStep.Commit, StepState.Failed), _steps);
        Assert.Contains("0.4.0", File.ReadAllText(PropsFile));
    }

    [Theory]
    [InlineData("ls-remote")]
    [InlineData("commit-tree")]
    public async Task A_commit_during_publishing_stops(string during)
    {
        var run = await SignedRun();
        Before(during, CommitSource);

        AssertStartedOver(await run.PublishAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("ls-remote")]
    [InlineData("commit-tree")]
    public async Task A_branch_switch_during_publishing_stops(string during)
    {
        var run = await SignedRun();
        Before(during, () => _repo.Git("switch", "-q", "-c", "other"));

        AssertStartedOver(await run.PublishAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_changelog_edited_during_the_public_commit_stops()
    {
        var run = await SignedRun();
        Before("commit-tree", () => File.AppendAllText(ChangelogFile, "- added by hand\r\n"));

        AssertStartedOver(await run.PublishAsync(CancellationToken.None));

        Assert.Contains("added by hand", File.ReadAllText(ChangelogFile));
    }

    [Theory]
    [InlineData("another commit")]
    [InlineData("another branch")]
    public async Task A_local_commit_that_is_not_on_top_of_the_built_one_on_main_is_not_pushed(string where)
    {
        var run = await SignedRun();
        Before("commit", () => _repo.Git(where == "another commit" ? ["commit", "-q", "--allow-empty", "-m", "in between"] : ["switch", "-q", "-c", "other"]));

        AssertHeldBack(await run.PublishAsync(CancellationToken.None));

        Assert.Empty(LocalPublicRefs());
    }

    [Theory]
    [InlineData(false, "nicht mit dem lokalen vergleichen")]
    [InlineData(true, "unterscheiden sich")]
    public async Task The_do_not_push_text_names_the_public_commit_and_the_reason(bool differ, string reason)
    {
        var run = await SignedRun();
        string? commit = null;
        _runner.Respond = (_, arguments) =>
        {
            if (arguments[0] != "diff-tree")
            {
                return null;
            }

            commit = arguments[^1];
            return differ ? new CommandResult(0, ["src/A.cs\0"]) : new CommandResult(128, []);
        };

        AssertHeldBack(await run.PublishAsync(CancellationToken.None));

        var line = Assert.Single(_log, text => text.Contains("Nicht pushen"));
        Assert.Contains($"git show {commit}", line);
        Assert.Contains(reason, line);
        Assert.Equal(differ, !line.Contains("nicht mit dem lokalen vergleichen"));
    }
}
