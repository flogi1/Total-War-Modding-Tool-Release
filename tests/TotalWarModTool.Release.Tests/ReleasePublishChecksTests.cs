using System.ComponentModel;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>What locks publishing only.</summary>
public sealed class ReleasePublishChecksTests : ReleaseChecksTestBase
{
    [Fact]
    public async Task A_ready_repository_with_an_empty_public_one_has_no_problems()
    {
        var result = await Check();

        Assert.Empty(result.Build);
        Assert.Empty(result.Publish);
        Assert.Equal([StepState.Running, StepState.Ok], _states);
        var listed = _runner.Calls.Single(call => call.Arguments.Contains("ls-remote"));
        Assert.Equal("0", listed.Environment!["GIT_TERMINAL_PROMPT"]);
        Assert.False(Called("fetch"));
        Assert.Contains(_runner.Calls, call => call.Program == @"C:\gh\gh.exe" && call.Line.EndsWith("auth status", StringComparison.Ordinal));
        Assert.DoesNotContain(_log, line => line.Contains("private-repo"));
    }

    [Theory]
    [InlineData("", "Kein Ersatzschlüssel hinterlegt.")]
    [InlineData("a public key", "Der Ersatzschlüssel ist derselbe wie der erste.")]
    public async Task A_missing_or_equal_spare_key_locks_only_publishing(string spare, string expected)
    {
        var result = await Check(Options() with { SparePublicKey = spare });

        Assert.Empty(result.Build);
        var problem = Assert.Single(result.Publish);
        Assert.StartsWith(expected, problem);
        Assert.EndsWith("Dann committen, das Werkzeug schließen, build-release-tool.bat ausführen und neu starten.", problem);
        Assert.Equal(StepState.Ok, _states[^1]);
    }

    [Fact]
    public async Task The_feed_needs_no_spare_key()
    {
        var result = await Check(Options() with { SparePublicKey = string.Empty, LocalFeedFolder = _dir.File("feed") });

        Assert.Empty(result.Build);
        Assert.Empty(result.Publish);
    }

    [Fact]
    public async Task The_published_state_is_fetched_and_accepted()
    {
        Publish(PublicCommitObject("Release v0.2.0"));

        var result = await Check();

        Assert.Empty(result.Publish);
        var fetch = _runner.Calls.Single(call => call.Arguments.Contains("fetch"));
        Assert.Equal("git fetch --quiet --no-tags public +refs/heads/main:refs/remotes/public/main", fetch.Line);
        Assert.Equal("0", fetch.Environment!["GIT_TERMINAL_PROMPT"]);
    }

    [Fact]
    public async Task A_published_state_the_local_branch_does_not_contain_locks_publishing()
    {
        _repo.Git("update-ref", "refs/heads/public", PublicCommitObject("Release v0.2.0"));
        var published = PublicCommitObject("Release v0.3.0");
        Publish(published);

        var result = await Check();

        Assert.Empty(result.Build);
        var problem = Assert.Single(result.Publish);
        var takeOver = problem.IndexOf($"git show {published}", StringComparison.Ordinal);
        Assert.True(takeOver >= 0, problem);
        Assert.True(problem.IndexOf($"git branch -f public {published}", StringComparison.Ordinal) > takeOver, problem);
        Assert.Contains("ins private Repo übernehmen", problem);
        Assert.Equal(StepState.Ok, _states[^1]);
    }

    [Fact]
    public async Task A_version_tag_on_github_is_a_problem()
    {
        var commit = PublicCommitObject("Release v0.4.0");
        Publish(commit);
        _repo.Git("push", "-q", Bare, $"{commit}:refs/tags/v0.4.0");

        var problem = Assert.Single((await Check()).Publish);

        Assert.Contains("GitHub hat den Tag v0.4.0 schon", problem);
        Assert.Contains("höhere Version", problem);
        var listed = _runner.Calls.Single(call => call.Arguments.Contains("ls-remote"));
        Assert.Equal("git ls-remote --heads --tags public", listed.Line);
    }

    [Fact]
    public async Task Other_tags_beside_main_are_fine()
    {
        var commit = PublicCommitObject("Release v0.2.0");
        Publish(commit);
        _repo.Git("push", "-q", Bare, $"{commit}:refs/tags/v0.2.0", $"{commit}:refs/tags/v0.4.01");

        Assert.Empty((await Check()).Publish);
    }

    [Fact]
    public async Task Tags_without_a_branch_are_a_problem()
    {
        _repo.Git("push", "-q", Bare, $"{PublicCommitObject("Release v0.2.0")}:refs/tags/v0.2.0");

        Assert.Contains("Tags, aber keinen Branch", Assert.Single((await Check()).Publish));
    }

    [Fact]
    public async Task Branches_without_main_are_a_problem()
    {
        Publish(PublicCommitObject("Release v0.2.0"), "other");

        var result = await Check();

        Assert.Contains("kein main", Assert.Single(result.Publish));
        Assert.False(Called("fetch"));
    }

    [Fact]
    public async Task An_unreachable_public_repository_is_a_problem_an_empty_one_is_not()
    {
        Assert.Empty((await Check()).Publish);
        Directory.Delete(Bare, recursive: true);

        var result = await Check();

        Assert.Empty(result.Build);
        Assert.Contains("nicht erreichbar", Assert.Single(result.Publish));
    }

    [Fact]
    public async Task A_failing_fetch_is_a_problem()
    {
        Publish(PublicCommitObject("Release v0.2.0"));
        Fail("fetch");

        Assert.Contains("git fetch", Assert.Single((await Check()).Publish));
    }

    [Fact]
    public async Task Missing_remote_and_login_lock_only_publishing()
    {
        _repo.Git("remote", "remove", "public");
        _runner.Respond = (program, _) => program.EndsWith("gh.exe", StringComparison.Ordinal) ? new CommandResult(1, []) : null;

        var result = await Check();

        Assert.Empty(result.Build);
        var remedy = Assert.Single(result.Publish, problem => problem.Contains("git remote add public https://github.com/alice/public-tool.git"));
        Assert.Contains($"git config {PushSetting} {PushRefspec}", remedy);
        Assert.Contains(result.Publish, problem => problem.Contains("auth login"));
        Assert.Equal(2, result.Publish.Count);
        Assert.False(Called("ls-remote"));
        Assert.Equal(StepState.Ok, _states[^1]);
    }

    [Fact]
    public async Task An_empty_repository_name_asks_no_remote()
    {
        var result = await Check(Options() with { PublicRepository = string.Empty });

        Assert.Empty(result.Build);
        Assert.Contains("UpdateProduct.cs", Assert.Single(result.Publish));
        Assert.False(Called("ls-remote"));
    }

    [Theory]
    [InlineData(PrivateUrl, "alice/private-repo")]
    [InlineData("https://github.com/Alice/Private-Repo", "alice/private-repo")]
    [InlineData("https://github.com/alice/somewhere-else.git", PublicRepository)]
    public async Task Public_pointing_to_the_private_or_a_wrong_repository_locks(string url, string configured)
    {
        _repo.Git("remote", "set-url", "public", url);
        Fail("ls-remote");

        var result = await Check(Options() with { PublicRepository = configured });

        Assert.Empty(result.Build);
        Assert.NotEmpty(result.Publish);
        Assert.All(result.Publish, problem => Assert.StartsWith("Remote public zeigt", problem));
        Assert.False(Called("ls-remote"));
        Assert.False(Called("fetch"));
    }

    [Fact]
    public async Task A_public_address_in_another_case_passes()
    {
        _repo.Git("remote", "set-url", "public", Path.Combine(_dir.Path, "Alice", "Public-Tool.git"));

        Assert.Empty((await Check()).Publish);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_push_address_that_is_not_the_public_repository_locks(bool second)
    {
        if (second)
        {
            _repo.Git("remote", "set-url", "--add", "--push", "public", Bare);
        }

        _repo.Git("remote", "set-url", "--add", "--push", "public", PrivateUrl);

        var result = await Check();

        Assert.Empty(result.Build);
        var problem = Assert.Single(result.Publish);
        const string Address = "https://github.com/alice/public-tool.git";
        Assert.Contains(
            second ? $"git config --replace-all remote.public.pushurl {Address}" : $"git remote set-url --push public {Address}",
            problem);
        Assert.DoesNotContain("private-repo", problem);
        Assert.DoesNotContain(_log, line => line.Contains("private-repo"));
        Assert.False(Called("ls-remote"));
        Assert.False(Called("fetch"));
    }

    [Fact]
    public async Task A_push_address_of_the_public_repository_passes()
    {
        _repo.Git("remote", "set-url", "--add", "--push", "public", Bare);

        Assert.Empty((await Check()).Publish);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("0123456789012345678901234567890123456789 refs/heads/main")]
    [InlineData("0123456789012345678901234567890123456789\tsomething else")]
    public async Task A_line_of_ls_remote_that_does_not_parse_is_a_problem(string line)
    {
        _runner.Respond = (_, arguments) => arguments.Contains("ls-remote") ? new CommandResult(0, [line]) : null;

        var result = await Check();

        Assert.Contains("ls-remote", Assert.Single(result.Publish));
        Assert.False(Called("fetch"));
    }

    [Theory]
    [InlineData(new string[0], "git config remote.public.push ")]
    [InlineData(new[] { "refs/heads/main:refs/heads/main" }, "git config remote.public.push ")]
    [InlineData(new[] { "+refs/heads/public:refs/heads/main" }, "git config remote.public.push ")]
    [InlineData(new[] { PushRefspec, "refs/heads/main" }, "git config --replace-all remote.public.push ")]
    [InlineData(new[] { PushRefspec, PushRefspec }, "git config --replace-all remote.public.push ")]
    public async Task A_push_setting_that_is_not_exactly_the_public_branch_locks_publishing(string[] values, string command)
    {
        _repo.Git("config", "--unset-all", PushSetting);
        foreach (var value in values)
        {
            _repo.Git("config", "--add", PushSetting, value);
        }

        var result = await Check();

        Assert.Empty(result.Build);
        Assert.Contains(command + PushRefspec, Assert.Single(result.Publish));
        Assert.False(Called("ls-remote"));
        Assert.False(Called("fetch"));
    }

    // Git itself: with the two commands of the remedy a short push cannot take the private branch along.
    [Fact]
    public async Task After_the_remedy_a_short_push_sends_only_the_public_branch()
    {
        _repo.Git("remote", "remove", "public");
        _repo.Git("remote", "add", "public", Bare);
        _repo.Git("config", PushSetting, PushRefspec);
        Assert.Empty((await Check()).Publish);
        var push = await _repo.Runner.RunAsync("git", ["push", "public"], _repo.Root, null, _ => { }, CancellationToken.None);

        // There is no branch public yet, so there is nothing to send.
        Assert.NotEqual(0, push.ExitCode);
        Assert.Empty(_repo.Git("-C", Bare, "for-each-ref"));

        var commit = PublicCommitObject("Release v0.2.0");
        _repo.Git("update-ref", "refs/heads/public", commit);
        _repo.Git("push", "-q", "public");

        Assert.Equal([$"{commit} refs/heads/main"], _repo.Git("-C", Bare, "for-each-ref", "--format=%(objectname) %(refname)"));
    }

    [Fact]
    public async Task An_existing_tag_locks_publishing()
    {
        _repo.Git("tag", "v0.4.0");

        var result = await Check();

        Assert.Empty(result.Build);
        Assert.Contains("v0.4.0", Assert.Single(result.Publish));
    }

    [Fact]
    public async Task A_missing_or_broken_gh_locks_publishing()
    {
        Assert.Contains("gh.exe", Assert.Single((await Check(Options() with { GhPath = null })).Publish));
        _runner.Respond = (program, _) => program.EndsWith("gh.exe", StringComparison.Ordinal) ? throw new Win32Exception(2) : null;

        Assert.Single((await Check()).Publish);
    }

    [Theory]
    [InlineData("refs/tags/v0.4.0")]
    [InlineData("get-url")]
    public async Task A_failing_git_call_locks_publishing(string argument)
    {
        Fail(argument);

        Assert.NotEmpty((await Check()).Publish);
    }
}
