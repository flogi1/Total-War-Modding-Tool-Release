namespace TotalWarModTool.Release.Tests;

/// <summary>Publishing that breaks after the local commit: nothing is taken back, the log says what is left to do.</summary>
public sealed class ReleaseRunPublishBreakTests : ReleaseRunPublishTestBase
{
    private void AssertCommitted(string before, ReleaseRun run)
    {
        Assert.Equal(["1"], _repo.Git("rev-list", "--count", $"{before}..HEAD"));
        run.Revert();
        Assert.Empty(run.NotRestored);
        Assert.Empty(Status());
        Assert.Contains("0.4.0", File.ReadAllText(PropsFile));
        Assert.Equal(3, run.Files.Count);
    }

    private string PageCommand(ReleaseRun run)
    {
        var files = run.Files.Select(file => file.Path);
        return ReleaseRun.CommandLine(
            GhPath,
            ["release", "create", "v0.4.0", .. files, "--repo", PublicRepository, "--title", "v0.4.0", "--notes-file", Path.Combine(Output(), "release-notes.md"), "--verify-tag"]);
    }

    [Theory]
    [InlineData("first push", 2)]
    [InlineData("second push", 1)]
    [InlineData("cancel during the commit", 2)]
    [InlineData("tag", 3)]
    public async Task A_break_after_the_commit_lists_the_missing_commands(string where, int gitCommands)
    {
        var run = await SignedRun();
        var before = Head();
        using var cancellation = new CancellationTokenSource();
        _runner.Respond = (_, arguments) =>
        {
            switch (where)
            {
                case "cancel during the commit" when arguments[0] == "commit":
                    cancellation.Cancel();
                    return null;
                case "first push" when arguments[0] == "push" && arguments[^1].EndsWith("refs/heads/main", StringComparison.Ordinal):
                case "second push" when arguments[0] == "push" && arguments[^1].EndsWith("refs/tags/v0.4.0", StringComparison.Ordinal):
                case "tag" when arguments[0] == "tag":
                    return new CommandResult(1, []);
                default:
                    return null;
            }
        };

        var result = await run.PublishAsync(cancellation.Token);

        Assert.Equal(PublishResult.PushIncomplete, result);
        var commit = _repo.Git("rev-parse", "refs/heads/public")[0];
        string[] git =
        [
            $"git tag --no-sign v0.4.0 {commit}",
            $"git push --no-follow-tags public {commit}:refs/heads/main",
            $"git push --no-follow-tags public {commit}:refs/tags/v0.4.0",
        ];
        Assert.Equal([.. git[^gitCommands..], PageCommand(run)], Listed());
        Assert.StartsWith(@"& 'C:\Program Files\GitHub CLI\gh.exe' release create v0.4.0 ", Listed()[^1]);
        Assert.EndsWith(" --verify-tag", Listed()[^1]);
        Assert.Contains(_log, line => line.Contains(_repo.Root) && line.Contains("ausführen"));
        Assert.True(File.Exists(Path.Combine(Output(), "release-notes.md")));
        Assert.Contains((ReleaseStep.Push, StepState.Failed), _steps);
        Assert.Empty(Gh);
        Assert.False(await run.RetryReleasePageAsync(CancellationToken.None));
        AssertCommitted(before, run);
    }

    // Changed between the public commit and the local one: the two would not be the same.
    [Theory]
    [InlineData("Readme/Changelog.txt")]
    [InlineData("src/A.cs")]
    public async Task A_local_commit_that_differs_from_the_public_one_is_not_pushed(string file)
    {
        var run = await SignedRun();
        var before = Head();
        _runner.Respond = (_, arguments) =>
        {
            if (arguments[0] != "commit")
            {
                return null;
            }

            File.AppendAllText(Path.Combine(_repo.Root, file), "// added by hand\r\n");
            if (file.StartsWith("src/", StringComparison.Ordinal))
            {
                _repo.Git("commit", "-q", "-m", "in between", "--", file);
            }

            return null;
        };

        Assert.Equal(PublishResult.PushIncomplete, await run.PublishAsync(CancellationToken.None));

        Assert.NotEqual(before, Head());
        Assert.Empty(LocalPublicRefs());
        Assert.Empty(Refs(Bare));
        Assert.Empty(Pushes);
        Assert.Empty(Listed());
        Assert.Contains(_log, line => line.StartsWith("FEHLER: ", StringComparison.Ordinal) && line.Contains("Nicht pushen"));
        Assert.Contains((ReleaseStep.Commit, StepState.Failed), _steps);
        Assert.False(await run.RetryReleasePageAsync(CancellationToken.None));
        Assert.Empty(Gh);
    }

    // Makes the real commit and then reports what the test wants; HEAD has moved in every case.
    private void CommitThen(Func<CommandResult> report, Func<IReadOnlyList<string>, CommandResult?>? other = null) =>
        _runner.Respond = (program, arguments) =>
        {
            if (program != "git" || arguments[0] != "commit")
            {
                return other?.Invoke(arguments);
            }

            _repo.Git([.. arguments]);
            return report();
        };

    // git can fail after HEAD has moved already, for example when it cannot write the index.
    [Fact]
    public async Task A_commit_that_happened_despite_its_exit_code_is_published_even_if_the_log_throws()
    {
        var run = await SignedRun();
        var before = Head();
        var broken = false;
        CommitThen(() =>
        {
            broken = true;
            return new CommandResult(128, []);
        });
        run.Log += _ =>
        {
            if (broken)
            {
                throw new InvalidOperationException("window closed");
            }
        };

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));
        AssertCommitted(before, run);
    }

    [Fact]
    public async Task A_commit_that_happened_despite_an_exception_is_published()
    {
        var run = await SignedRun();
        var before = Head();
        CommitThen(() => throw new IOException("pipe broken"));

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));
        AssertCommitted(before, run);
    }

    [Fact]
    public async Task A_commit_that_cannot_be_verified_is_not_reverted_and_not_pushed()
    {
        var run = await SignedRun();
        var before = Head();
        CommitThen(() => new CommandResult(128, []), arguments => arguments[0] == "log" && arguments.Contains("HEAD") ? new CommandResult(128, []) : null);

        Assert.Equal(PublishResult.PushIncomplete, await run.PublishAsync(CancellationToken.None));

        Assert.Empty(Pushes);
        Assert.Empty(LocalPublicRefs());
        Assert.Empty(Listed());
        Assert.Contains(_log, line => line.StartsWith("FEHLER: ", StringComparison.Ordinal) && line.Contains("Nicht pushen"));
        Assert.Contains((ReleaseStep.Commit, StepState.Failed), _steps);
        AssertCommitted(before, run);
    }

    [Fact]
    public async Task A_failing_release_page_is_the_only_step_that_is_repeated()
    {
        var run = await SignedRun();
        _runner.Respond = (_, arguments) => arguments[0] == "release" ? new CommandResult(1, []) : null;

        Assert.Equal(PublishResult.PageMissing, await run.PublishAsync(CancellationToken.None));

        Assert.Equal(2, Refs(Bare).Count);
        Assert.Equal([PageCommand(run)], Listed());
        Assert.Contains((ReleaseStep.GitHubRelease, StepState.Failed), _steps);
        Assert.Contains("main liegt noch nicht im privaten Repo. Bei Gelegenheit: git push origin main", _log);
        _runner.Respond = null;
        _runner.Calls.Clear();

        Assert.True(await run.RetryReleasePageAsync(CancellationToken.None));

        Assert.Single(_runner.Calls);
        Assert.Contains("--verify-tag", Assert.Single(Gh).Arguments);
        Assert.Equal((ReleaseStep.GitHubRelease, StepState.Ok), _steps[^1]);
    }

    [Fact]
    public async Task A_cancel_during_gh_leaves_only_the_page_missing()
    {
        var run = await SignedRun();
        _runner.Respond = (_, arguments) => arguments[0] == "release" ? throw new OperationCanceledException() : null;

        Assert.Equal(PublishResult.PageMissing, await run.PublishAsync(CancellationToken.None));

        Assert.Contains("Abgebrochen.", _log);
        Assert.False(await run.RetryReleasePageAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task After_the_commit_nothing_is_built_again()
    {
        var run = await SignedRun();
        var before = Head();
        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));
        _runner.Calls.Clear();

        Assert.False(await run.BuildAsync(CancellationToken.None));
        Assert.Equal(PublishResult.NotReady, await run.PublishAsync(CancellationToken.None));

        Assert.Empty(_runner.Calls);
        Assert.True(File.Exists(run.Files[0].Path));
        AssertCommitted(before, run);
    }

    [Fact]
    public async Task Handlers_that_throw_after_the_commit_do_not_change_the_result()
    {
        var run = await SignedRun();
        var committed = false;
        When("diff-tree", () => committed = true);
        run.Log += _ =>
        {
            if (committed)
            {
                throw new InvalidOperationException("window closed");
            }
        };
        run.StepChanged += (_, _) =>
        {
            if (committed)
            {
                throw new InvalidOperationException("window closed");
            }
        };

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));

        Assert.True(committed);
        Assert.Equal(2, Refs(Bare).Count);
        Assert.Single(Gh);
    }
}
