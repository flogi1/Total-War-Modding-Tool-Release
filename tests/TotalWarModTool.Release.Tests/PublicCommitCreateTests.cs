using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>The public commit itself: its parent, its content and its identity.</summary>
public sealed class PublicCommitCreateTests : PublicCommitTestBase
{
    [Fact]
    public async Task The_first_public_commit_has_no_parent()
    {
        var result = await Create();

        Assert.Null(result.Error);
        Assert.Empty(Parents(result.Commit!));
    }

    [Fact]
    public async Task The_second_public_commit_has_the_previous_one_as_parent()
    {
        var first = (await Create()).Commit!;
        _repo.Git("update-ref", "refs/heads/public", first);
        var second = (await Create(published: first)).Commit!;

        Assert.Equal([first], Parents(second));
    }

    [Fact]
    public async Task Without_the_local_branch_it_builds_on_the_published_state()
    {
        var published = _repo.Git("commit-tree", ReadmeTree(), "-m", "README from GitHub")[0];

        var result = await Create(published: published);

        Assert.Null(result.Error);
        Assert.Equal([published], Parents(result.Commit!));
    }

    [Fact]
    public async Task A_stale_tracking_ref_does_not_hide_an_unchecked_commit()
    {
        var leaked = Commit("HEAD^{tree}", "Release v0.3.0");
        PublishLocally(leaked);
        _repo.Git("update-ref", "refs/remotes/public/main", leaked);

        var result = await Create();

        Assert.Null(result.Commit);
        Assert.Contains(leaked, result.Error);
    }

    [Fact]
    public async Task A_stale_tracking_ref_does_not_become_the_parent()
    {
        _repo.Git("update-ref", "refs/remotes/public/main", Commit(await PublicTree(), "Release v0.3.0"));

        var result = await Create();

        Assert.Null(result.Error);
        Assert.Empty(Parents(result.Commit!));
    }

    [Fact]
    public async Task A_failing_parent_lookup_is_an_error_not_the_first_release()
    {
        var runner = new FakeCommandRunner(arguments => arguments.Contains("refs/heads/public") ? new CommandResult(128, []) : null);

        var result = await Create(runner);

        Assert.Null(result.Commit);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task The_public_commit_has_no_private_entries_and_the_public_identity()
    {
        var commit = (await Create()).Commit!;

        Assert.Equal([Props, "README.md", Changelog, "src/Über uns.cs"], Files(commit));
        Assert.Equal(Identity, _repo.Git("log", "-1", "--format=%an <%ae>", commit)[0]);
        Assert.Equal(Identity, _repo.Git("log", "-1", "--format=%cn <%ce>", commit)[0]);
        Assert.Equal("Release v0.4.0", _repo.Git("log", "-1", "--format=%B", commit)[0]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_wrong_identity_is_an_error(bool authorIsPublic, bool committerIsPublic)
    {
        const string Private = "Privat <privat@example.com>";
        var people = $"{(authorIsPublic ? Identity : Private)}|{(committerIsPublic ? Identity : Private)}";
        var runner = new FakeCommandRunner(arguments => arguments.Contains("log") ? new CommandResult(0, [people]) : null);

        var result = await Create(runner);

        Assert.Null(result.Commit);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task The_public_tree_is_the_later_private_commit_without_the_private_entries()
    {
        _repo.Git("config", "core.autocrlf", "true");
        _repo.Write(Props, "0.4.0\r\n");
        _repo.Write(Changelog, "v0.4.0\r\n");

        var commit = (await Create()).Commit!;
        _repo.Git("add", "--", Props, Changelog);
        _repo.Git("commit", "-q", "-m", "chore(release): v0.4.0");

        var different = _repo.Git("diff", "--name-only", "-z", commit, "HEAD")
            .SelectMany(line => line.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            .Select(file => file.Split('/')[0])
            .Distinct()
            .Order(StringComparer.Ordinal);
        Assert.Equal(["Backlog.txt", "CLAUDE.md", "Wissensbasis", "docs"], different);
    }

    [Fact]
    public async Task Working_tree_index_and_refs_stay_untouched_and_no_temp_index_is_left()
    {
        _repo.Write(Props, "0.4.0\n");
        var status = _repo.Git("status", "--porcelain");
        var index = _repo.Git("ls-files", "-s");
        var refs = _repo.Git("for-each-ref");
        var runner = new FakeCommandRunner();

        var result = await Create(runner);

        Assert.Null(result.Error);
        Assert.Equal(status, _repo.Git("status", "--porcelain"));
        Assert.Equal(index, _repo.Git("ls-files", "-s"));
        Assert.Equal(refs, _repo.Git("for-each-ref"));
        Assert.NotEmpty(runner.IndexFiles);
        Assert.All(runner.IndexFiles, file => Assert.False(File.Exists(file)));
    }

    [Theory]
    [InlineData("add")]
    [InlineData("commit-tree")]
    [InlineData("merge-base")]
    [InlineData("rev-list")]
    [InlineData("log")]
    public async Task A_failing_step_of_the_commit_is_an_error(string command)
    {
        PublishLocally((await Create()).Commit!);
        var runner = new FakeCommandRunner(arguments => arguments.Contains(command) ? new CommandResult(128, []) : null);

        var result = await Create(runner);

        Assert.Null(result.Commit);
        Assert.NotNull(result.Error);
    }
}
