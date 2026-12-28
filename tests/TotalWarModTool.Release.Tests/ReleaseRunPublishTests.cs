using System.Text;

namespace TotalWarModTool.Release.Tests;

/// <summary>Publishing that goes through.</summary>
public sealed class ReleaseRunPublishTests : ReleaseRunPublishTestBase
{
    private static readonly string Identity = $"{ReleaseProduct.PublicName} <{ReleaseProduct.PublicEmail}>";

    [Fact]
    public async Task Publishing_reaches_only_the_public_repository()
    {
        var run = await SignedRun();
        var before = Head();

        var result = await run.PublishAsync(CancellationToken.None);

        Assert.Equal(PublishResult.Published, result);
        var commit = _repo.Git("-C", Bare, "rev-parse", "main")[0];
        Assert.Equal([$"refs/heads/main {commit}", $"refs/tags/v0.4.0 {commit}"], Refs(Bare));
        Assert.Equal([$"{Identity}|{Identity}"], _repo.Git("-C", Bare, "log", "--format=%an <%ae>|%cn <%ce>", "main"));
        Assert.Equal(
            [".gitignore", "Directory.Build.props", "Readme/Changelog.txt", "src/A.cs"],
            _repo.Git("-C", Bare, "ls-tree", "-r", "--name-only", "main"));
        Assert.Empty(Refs(Private));
        Assert.Equal(["1"], _repo.Git("rev-list", "--count", $"{before}..HEAD"));
        Assert.Equal(
            ["Directory.Build.props", "Readme/Changelog.txt"],
            _repo.Git("diff-tree", "--no-commit-id", "--name-only", "-r", "HEAD"));
        Assert.Equal(["chore(release): v0.4.0"], _repo.Git("log", "-1", "--format=%s"));
        Assert.Empty(Status());
        Assert.Equal([commit], _repo.Git("rev-parse", "refs/heads/public"));
        Assert.Equal([commit], _repo.Git("rev-parse", "refs/tags/v0.4.0"));

        Assert.Equal(
            [$"git push --no-follow-tags public {commit}:refs/heads/main", $"git push --no-follow-tags public {commit}:refs/tags/v0.4.0"],
            Pushes.Select(call => call.Line));
        Assert.All(Pushes, call => Assert.Equal("0", call.Environment!["GIT_TERMINAL_PROMPT"]));

        var notes = Path.Combine(Output(), "release-notes.md");
        Assert.Equal(
            ["release", "create", "v0.4.0", .. run.Files.Select(file => file.Path), "--repo", PublicRepository, "--title", "v0.4.0", "--notes-file", notes, "--verify-tag"],
            Assert.Single(Gh).Arguments);
        Assert.Equal(3, run.Files.Count);
        Assert.Contains("umlauts äöü", run.Notes);
        Assert.Equal("New\r\n- umlauts äöü\r\n", run.Notes);
        Assert.Equal(Encoding.UTF8.GetBytes("### New\r\n\r\n- umlauts äöü\r\n"), File.ReadAllBytes(notes));
        Assert.Contains("main liegt noch nicht im privaten Repo. Bei Gelegenheit: git push origin main", _log);
        Assert.Equal(
            [ReleaseStep.Checks, ReleaseStep.PublicCommit, ReleaseStep.Commit, ReleaseStep.Push, ReleaseStep.GitHubRelease],
            _steps.Where(step => step.State == StepState.Ok).Select(step => step.Step));
    }

    [Fact]
    public async Task The_second_release_builds_on_the_first()
    {
        Assert.Equal(PublishResult.Published, await (await SignedRun()).PublishAsync(CancellationToken.None));
        var first = _repo.Git("-C", Bare, "rev-parse", "main")[0];
        AddEntry("b");

        var result = await (await SignedRun("0.5.0")).PublishAsync(CancellationToken.None);

        Assert.Equal(PublishResult.Published, result);
        Assert.Equal([first], _repo.Git("-C", Bare, "rev-parse", "main~1"));
        Assert.Equal(["2"], _repo.Git("-C", Bare, "rev-list", "--count", "main"));
    }

    [Fact]
    public async Task A_readme_created_on_github_becomes_the_parent()
    {
        var readme = _repo.Git("-c", "user.name=web-flow", "commit-tree", "HEAD:src", "-m", "Initial commit")[0];
        Publish(readme);

        var result = await (await SignedRun()).PublishAsync(CancellationToken.None);

        Assert.Equal(PublishResult.Published, result);
        Assert.Equal([readme], _repo.Git("-C", Bare, "rev-parse", "main~1"));
    }

    // The tracking ref still names the old state; every local commit is pushed again and was checked again.
    [Fact]
    public async Task A_public_repository_created_again_gets_the_whole_branch()
    {
        Assert.Equal(PublishResult.Published, await (await SignedRun()).PublishAsync(CancellationToken.None));
        _repo.Git("-C", Bare, "update-ref", "-d", "refs/heads/main");
        _repo.Git("-C", Bare, "update-ref", "-d", "refs/tags/v0.4.0");
        AddEntry("b");

        var result = await (await SignedRun("0.5.0")).PublishAsync(CancellationToken.None);

        Assert.Equal(PublishResult.Published, result);
        Assert.Equal(["2"], _repo.Git("-C", Bare, "rev-list", "--count", "main"));
    }

    [Fact]
    public async Task The_notes_for_GitHub_are_Markdown_and_the_question_stays_plain()
    {
        _repo.Write("Readme/Changelog.txt", "Unreleased\r\nNew\r\n- a\r\nChanged\r\nFixed\r\n- b\r\n  more\r\n");
        _repo.Commit("two groups");
        var run = await SignedRun();

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));

        Assert.Equal("New\r\n- a\r\nFixed\r\n- b\r\n  more\r\n", run.Notes);
        Assert.Equal(
            "### New\r\n\r\n- a\r\n\r\n### Fixed\r\n\r\n- b\r\n  more\r\n",
            File.ReadAllText(Path.Combine(Output(), "release-notes.md")));
    }

    [Fact]
    public async Task A_ready_check_changes_nothing()
    {
        var run = await SignedRun();
        var head = Head();

        Assert.Null(await run.CheckPublishAsync(CancellationToken.None));

        Assert.Equal(head, Head());
        Assert.Empty(LocalPublicRefs());
        Assert.Empty(Refs(Bare));
        Assert.Equal(2, Status().Count);
        Assert.Equal(3, run.Files.Count);
        Assert.Equal([ReleaseStep.Checks, ReleaseStep.Checks], _steps.Select(step => step.Step));
    }

    [Fact]
    public async Task The_test_runner_starts_git_only_in_the_test_folders()
    {
        // The output folder of the tests lies in the real repository; --version changes nothing if the guard fails.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _runner.RunAsync("git", ["--version"], AppContext.BaseDirectory, null, _ => { }, CancellationToken.None));
    }

    [Fact]
    public async Task The_log_holds_no_NUL_characters()
    {
        var run = await SignedRun();

        Assert.Equal(PublishResult.Published, await run.PublishAsync(CancellationToken.None));

        Assert.DoesNotContain(_log, line => line.Contains('\0'));
    }

    [Fact]
    public void Typographic_quotes_are_doubled_like_the_plain_one()
    {
        // PowerShell ends a single quoted text at each of these.
        Assert.Equal(
            "git 'a\u2018\u2018b\u2019\u2019c\u201A\u201Ad\u201B\u201B'",
            ReleaseRun.CommandLine("git", ["a\u2018b\u2019c\u201Ad\u201B"]));
    }

    [Fact]
    public void A_listed_command_is_written_for_PowerShell()
    {
        Assert.Equal(
            @"git push public 'a b' 'it''s' '$x' abc:refs/heads/main",
            ReleaseRun.CommandLine("git", ["push", "public", "a b", "it's", "$x", "abc:refs/heads/main"]));
        Assert.Equal(@"& 'C:\gh\gh.exe' release 'C:\my folder\a.zip'", ReleaseRun.CommandLine(@"C:\gh\gh.exe", ["release", @"C:\my folder\a.zip"]));
    }
}
