using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>What the next public commit goes on, and what would be pushed along.</summary>
public sealed class PublicCommitParentTests : PublicCommitTestBase
{
    [Theory]
    [InlineData("0123456789012345678901234567890123456789")]
    [InlineData("refs/heads/nothing")]
    public async Task A_published_state_that_is_not_in_the_repository_is_an_error(string published)
    {
        var parent = await CheckParent(published);

        Assert.Null(parent.Commit);
        Assert.Contains("ließ sich nicht prüfen", parent.Error);
        Assert.Null((await Create(published: published)).Commit);
    }

    [Fact]
    public async Task A_published_state_that_the_local_branch_does_not_contain_is_an_error()
    {
        var tree = await PublicTree();
        PublishLocally(Commit(tree, "Release v0.3.0"));
        var published = Commit(tree, "Release v0.2.0");

        var parent = await CheckParent(published);

        Assert.Null(parent.Commit);
        Assert.Contains("GitHub main hat Commits, die der lokale Branch public nicht enthält", parent.Error);
        Assert.Contains($"git branch -f public {published}", parent.Error);
        Assert.Contains($"Lokale Commits, die GitHub nicht hat, fallen dabei weg: git log {published}..public", parent.Error);
        Assert.Null((await Create(published: published)).Commit);
    }

    [Fact]
    public async Task The_parent_is_the_local_branch_else_the_published_state_else_none()
    {
        Assert.Equal(new PublicParent(null, null), await CheckParent());

        var published = Commit(await PublicTree(), "Release v0.2.0");
        Assert.Equal(new PublicParent(published, null), await CheckParent(published));

        var local = Commit(await PublicTree(), "Release v0.3.0", parent: published);
        PublishLocally(local);
        Assert.Equal(new PublicParent(local, null), await CheckParent(published));
    }

    [Fact]
    public async Task Shared_history_of_the_published_state_says_that_it_may_be_on_GitHub()
    {
        var parent = await CheckParent("HEAD");

        Assert.Contains("schon private Geschichte auf GitHub", parent.Error);
        Assert.DoesNotContain("nicht von diesem Tool", parent.Error);
    }

    [Fact]
    public async Task Shared_history_of_the_local_branch_says_to_look_at_it()
    {
        PublishLocally(_repo.Git("rev-parse", "HEAD")[0]);

        var parent = await CheckParent();

        Assert.Contains("nicht von diesem Tool", parent.Error);
        Assert.Contains("git log public", parent.Error);
    }

    [Theory]
    [InlineData("rev-parse")]
    [InlineData("merge-base")]
    [InlineData("rev-list")]
    [InlineData("log")]
    [InlineData("read-tree")]
    [InlineData("ls-tree")]
    [InlineData("checkout-index")]
    public async Task A_technical_failure_says_so(string command)
    {
        PublishLocally(Commit(await PublicTree(), "Release v0.3.0"));
        var runner = new FakeCommandRunner(arguments => arguments.Contains(command) ? new CommandResult(128, []) : null);

        var parent = await CheckParent(runner: runner);

        Assert.StartsWith("Der Branch public ließ sich nicht prüfen:", parent.Error);
        Assert.Contains(command, parent.Error);
        Assert.DoesNotContain("nicht von diesem Tool", parent.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_old_release_commit_that_fails_todays_marks_says_how_to_drop_it(bool isPublished)
    {
        var tree = await PublicTree();
        var published = isPublished ? Commit(tree, "Release v0.2.0") : null;
        var old = Commit(tree, "Release v0.3.0", parent: published);
        PublishLocally(old);
        var today = _marks with { Source = [new PrivateMark("Benutzerpfad", "hello")] };

        var parent = await CheckParent(published, marks: today);

        Assert.Null(parent.Commit);
        Assert.Contains("README.md: Benutzerpfad", parent.Error);
        Assert.Contains(isPublished ? $"git branch -f public {published}" : "git branch -D public", parent.Error);
        Assert.Contains("git tag -d v0.3.0", parent.Error);
        Assert.DoesNotContain("nicht von diesem Tool", parent.Error);
    }

    [Fact]
    public async Task A_foreign_commit_below_a_bad_tree_says_to_look_at_it()
    {
        var tree = await PublicTree();
        var foreign = Commit(tree, "sync");
        PublishLocally(Commit(tree, "Release v0.3.0", parent: foreign));

        var parent = await CheckParent(marks: _marks with { Source = [new PrivateMark("Benutzerpfad", "hello")] });

        Assert.Contains("git log public", parent.Error);
        Assert.Contains(foreign, parent.Error);
        Assert.DoesNotContain("git branch", parent.Error);
    }

    [Fact]
    public async Task Dropping_unpublished_commits_names_all_their_tags()
    {
        var tree = await PublicTree();
        var older = Commit(tree, "Release v0.3.0");
        PublishLocally(Commit(tree, "Release v0.4.0", parent: older));

        var parent = await CheckParent(marks: _marks with { Source = [new PrivateMark("Benutzerpfad", "hello")] });

        Assert.Contains("git tag -d v0.4.0 v0.3.0", parent.Error);
        Assert.Contains("alle noch nicht veröffentlichten Commits von public", parent.Error);
        Assert.Contains("Pushe den Branch public nicht", parent.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_parent_with_shared_history_stops(bool local)
    {
        if (local)
        {
            PublishLocally(_repo.Git("rev-parse", "HEAD")[0]);
        }

        var result = await Create(published: local ? null : "HEAD");

        Assert.Null(result.Commit);
        Assert.Contains("teilt Geschichte", result.Error);
    }

    [Fact]
    public async Task An_unrelated_commit_with_the_private_tree_stops()
    {
        PublishLocally(Commit("HEAD^{tree}", "Release v0.3.0"));

        var result = await Create();

        Assert.Null(result.Commit);
        Assert.Contains("private Einträge", result.Error);
        Assert.Contains("git branch -D public", result.Error);
    }

    [Theory]
    [InlineData("sync")]
    [InlineData("Release v0.3")]
    [InlineData("Release v0.3.0-beta")]
    [InlineData("Release v0.3.0\n\nwith a body")]
    public async Task The_public_identity_with_another_message_stops(string message)
    {
        PublishLocally(Commit(await PublicTree(), message));

        await AssertForeignPublicBranch();
    }

    [Fact]
    public async Task An_unpublished_commit_with_a_private_identity_stops()
    {
        PublishLocally(Commit(await PublicTree(), "Release v0.3.0", email: "privat@example.com"));

        await AssertForeignPublicBranch();
    }

    [Fact]
    public async Task A_bad_commit_below_a_good_one_stops()
    {
        var tree = await PublicTree();
        var bad = Commit(tree, "sync");
        PublishLocally(Commit(tree, "Release v0.3.0", parent: bad));

        await AssertForeignPublicBranch();
    }

    [Fact]
    public async Task A_published_commit_of_another_kind_does_not_block()
    {
        var readme = Commit(await PublicTree(), "Initial commit", email: "someone@example.com");
        var release = Commit(await PublicTree(), "Release v0.3.0", parent: readme);
        PublishLocally(release);

        var result = await Create(published: readme);

        Assert.Null(result.Error);
        Assert.Equal([release], Parents(result.Commit!));
    }
}
