using System.Text;

namespace TotalWarModTool.Release.Tests;

/// <summary>Publishing that stops before the local commit: nothing is left behind.</summary>
public sealed class ReleaseRunPublishStopTests : ReleaseRunPublishTestBase
{
    private void AssertNothingPublished(string head)
    {
        Assert.Equal(head, Head());
        Assert.Empty(LocalPublicRefs());
        Assert.Empty(Refs(Bare));
        Assert.Empty(Pushes);
        Assert.Empty(Gh);
    }

    private void AssertDiscarded(ReleaseRun run)
    {
        Assert.Empty(run.Files);
        Assert.Equal(SignResult.VerifyFailed, run.Sign(TestKeys.Password));
    }

    [Fact]
    public async Task A_private_mark_leaves_no_commit_no_branch_and_no_tag()
    {
        _repo.Write("src/B.cs", "// privat@example.com\n");
        _repo.Commit("mark");
        var run = await SignedRun();
        var head = Head();

        Assert.Equal(PublishResult.StartOver, await run.PublishAsync(CancellationToken.None));

        AssertNothingPublished(head);
        Assert.Empty(Status());
        Assert.Contains((ReleaseStep.PublicCommit, StepState.Failed), _steps);
        AssertDiscarded(run);

        File.Delete(Path.Combine(_repo.Root, "src", "B.cs"));
        _repo.Commit("mark removed");
        Assert.Equal(PublishResult.Published, await (await SignedRun()).PublishAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_changelog_edited_after_the_build_stops_and_stays(bool checkOnly)
    {
        var run = await SignedRun();
        var head = Head();
        File.AppendAllText(ChangelogFile, "- added by hand\r\n");
        var edited = File.ReadAllBytes(ChangelogFile);

        var result = checkOnly ? await run.CheckPublishAsync(CancellationToken.None) : await run.PublishAsync(CancellationToken.None);

        Assert.Equal(PublishResult.StartOver, result);
        AssertNothingPublished(head);
        Assert.Equal(edited, File.ReadAllBytes(ChangelogFile));
        Assert.Contains("0.3.0", File.ReadAllText(PropsFile));
        Assert.Contains(_log, line => line.StartsWith("Changelog.txt wurde seit dem Bauen geändert", StringComparison.Ordinal));
        Assert.Contains(_log, line => line.StartsWith("FEHLER: ", StringComparison.Ordinal) && line.Contains("neu bauen"));
        AssertDiscarded(run);
    }

    [Fact]
    public async Task A_new_commit_after_the_build_stops()
    {
        var run = await SignedRun();
        _repo.Git("commit", "-q", "--allow-empty", "-m", "more");
        var head = Head();

        Assert.Equal(PublishResult.StartOver, await run.PublishAsync(CancellationToken.None));

        AssertNothingPublished(head);
        Assert.Empty(Status());
    }

    [Fact]
    public async Task Another_branch_at_the_same_commit_stops()
    {
        var run = await SignedRun();
        _repo.Git("switch", "-q", "-c", "other");
        var head = Head();

        Assert.Equal(PublishResult.StartOver, await run.PublishAsync(CancellationToken.None));

        AssertNothingPublished(head);
        Assert.Empty(Status());
    }

    [Theory]
    [InlineData("src/New.cs")]
    [InlineData("src/A.cs")]
    public async Task Another_change_after_the_build_stops(string file)
    {
        var run = await SignedRun();
        var head = Head();
        _repo.Write(file, "changed");

        Assert.Equal(PublishResult.StartOver, await run.PublishAsync(CancellationToken.None));

        AssertNothingPublished(head);
        Assert.Contains(_log, line => line.Contains(file));
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("deleted")]
    [InlineData("staged")]
    public async Task A_private_file_that_changed_during_the_build_does_not_stop_publishing(string change)
    {
        _repo.Write("Backlog.txt", "one\n");
        _repo.Commit("backlog");
        var file = Path.Combine(_repo.Root, "Backlog.txt");
        When("build", () =>
        {
            if (change == "deleted")
            {
                File.Delete(file);
                return;
            }

            File.WriteAllText(file, "two\n");
            if (change == "staged")
            {
                _repo.Git("add", "Backlog.txt");
            }
        });
        var run = await SignedRun();
        _runner.Respond = null;

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));

        // Still changed and not committed.
        var state = change switch { "deleted" => " D", "staged" => "M ", _ => " M" };
        Assert.Equal([$"{state} Backlog.txt"], Status());
        Assert.Equal(["one"], _repo.Git("show", "HEAD:Backlog.txt"));
        Assert.DoesNotContain("Backlog.txt", _repo.Git("-C", Bare, "ls-tree", "--name-only", "main"));
    }

    [Fact]
    public async Task A_change_during_the_checks_stops_too()
    {
        var run = await SignedRun();
        var head = Head();
        When("ls-remote", () => File.AppendAllText(ChangelogFile, "- added by hand\r\n"));

        Assert.Equal(PublishResult.StartOver, await run.PublishAsync(CancellationToken.None));

        AssertNothingPublished(head);
        Assert.Contains("added by hand", File.ReadAllText(ChangelogFile));
    }

    [Fact]
    public async Task Without_login_nothing_happens_and_the_next_click_works()
    {
        var run = await SignedRun();
        var head = Head();
        var changelog = File.ReadAllBytes(ChangelogFile);
        _runner.Respond = (_, arguments) => arguments[0] == "auth" ? new CommandResult(1, []) : null;

        Assert.Equal(PublishResult.NotReady, await run.PublishAsync(CancellationToken.None));

        AssertNothingPublished(head);
        Assert.Equal(changelog, File.ReadAllBytes(ChangelogFile));
        Assert.Equal(3, run.Files.Count);
        Assert.Contains(_log, line => line.StartsWith("FEHLER: gh ist nicht angemeldet", StringComparison.Ordinal));

        _runner.Respond = null;
        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));
        Assert.DoesNotContain(_runner.Calls, call => call.Program == "dotnet");
    }

    [Theory]
    [InlineData("status")]
    [InlineData("--show-current")]
    [InlineData("user.email")]
    [InlineData("ls-remote")]
    public async Task A_git_call_that_fails_during_the_checks_keeps_the_package(string argument)
    {
        var run = await SignedRun();
        var head = Head();
        Fail(argument);

        Assert.Equal(PublishResult.NotReady, await run.PublishAsync(CancellationToken.None));

        AssertNothingPublished(head);
        Assert.Equal(3, run.Files.Count);
        Assert.Equal(2, Status().Count);
    }

    [Fact]
    public async Task A_foreign_public_branch_keeps_the_package()
    {
        var run = await SignedRun();
        var head = Head();
        var foreign = _repo.Git("commit-tree", "HEAD:src", "-m", "by hand")[0];
        _repo.Git("update-ref", "refs/heads/public", foreign);

        Assert.Equal(PublishResult.NotReady, await run.PublishAsync(CancellationToken.None));

        Assert.Equal(head, Head());
        Assert.Empty(Refs(Bare));
        Assert.Equal(3, run.Files.Count);
        Assert.Contains(_log, line => line.Contains("git log public"));
    }

    // The public repository was deleted and created again empty, while the tracking ref still says it has the commit.
    [Fact]
    public async Task An_empty_public_repository_gets_every_local_commit_checked_again()
    {
        var run = await SignedRun();
        var withPrivateFiles = _repo.Git(
            "-c", $"user.name={ReleaseProduct.PublicName}", "-c", $"user.email={ReleaseProduct.PublicEmail}",
            "commit-tree", "HEAD^{tree}", "-m", "Release v0.2.0")[0];
        _repo.Git("update-ref", "refs/heads/public", withPrivateFiles);
        _repo.Git("update-ref", "refs/remotes/public/main", withPrivateFiles);

        Assert.Equal(PublishResult.NotReady, await run.PublishAsync(CancellationToken.None));

        Assert.Empty(Refs(Bare));
        Assert.Empty(Pushes);
        Assert.Contains(_log, line => line.Contains(withPrivateFiles) && line.Contains("besteht die heutigen Prüfungen nicht"));
    }

    [Fact]
    public async Task Cancelling_the_checks_discards_the_run()
    {
        var run = await SignedRun();
        var head = Head();
        using var cancellation = new CancellationTokenSource();
        When("ls-remote", cancellation.Cancel);

        Assert.Equal(PublishResult.StartOver, await run.PublishAsync(cancellation.Token));

        AssertNothingPublished(head);
        Assert.Empty(Status());
        Assert.Contains("Abgebrochen.", _log);
        AssertDiscarded(run);
    }

    [Fact]
    public async Task A_cancel_before_the_local_commit_reverts()
    {
        var run = await SignedRun();
        var head = Head();
        using var cancellation = new CancellationTokenSource();
        When("commit-tree", cancellation.Cancel);

        Assert.Equal(PublishResult.StartOver, await run.PublishAsync(cancellation.Token));

        AssertNothingPublished(head);
        Assert.Empty(Status());
    }

    [Fact]
    public async Task A_failing_commit_reverts()
    {
        var run = await SignedRun();
        var head = Head();
        _runner.Respond = (_, arguments) => arguments[0] == "commit" ? new CommandResult(1, []) : null;

        Assert.Equal(PublishResult.StartOver, await run.PublishAsync(CancellationToken.None));

        AssertNothingPublished(head);
        Assert.Empty(Status());
        Assert.Contains((ReleaseStep.Commit, StepState.Failed), _steps);
        AssertDiscarded(run);
    }

    [Fact]
    public async Task Without_a_signed_package_nothing_is_done()
    {
        var run = NewRun();
        Assert.True(await run.BuildAsync(CancellationToken.None));
        _runner.Calls.Clear();

        Assert.Equal(PublishResult.NotReady, await run.PublishAsync(CancellationToken.None));
        Assert.Equal(PublishResult.NotReady, await run.CheckPublishAsync(CancellationToken.None));
        Assert.False(await run.RetryReleasePageAsync(CancellationToken.None));

        Assert.Empty(_runner.Calls);
        Assert.Equal(2, Status().Count);
    }

    [Fact]
    public async Task Revert_discards_the_signed_run()
    {
        var run = await SignedRun();
        var signature = Path.Combine(Output(), TotalWarModTool.Updates.UpdateProduct.SignatureName);
        File.Delete(signature);

        run.Revert();

        AssertDiscarded(run);
        Assert.False(File.Exists(signature));
        Assert.Equal(PublishResult.NotReady, await run.PublishAsync(CancellationToken.None));
    }
}
