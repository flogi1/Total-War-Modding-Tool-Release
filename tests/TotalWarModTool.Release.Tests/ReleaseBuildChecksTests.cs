using System.ComponentModel;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>What locks building, and the checks as a whole.</summary>
public sealed class ReleaseBuildChecksTests : ReleaseChecksTestBase
{
    [Theory]
    [InlineData("--show-current", "git branch")]
    [InlineData("status", "git status")]
    [InlineData("public", "git remote get-url public")]
    [InlineData("origin", "git remote get-url origin")]
    [InlineData("--push", "git remote get-url --push")]
    [InlineData("--get-all", "git config --get-all remote.public.push")]
    public async Task A_failed_git_call_names_a_remedy(string argument, string command)
    {
        // "get-url public" and "get-url --push" both end in "public": only the call with that last argument fails.
        _runner.Respond = (_, arguments) =>
            (argument is "public" or "origin"
                ? arguments.Count == 3 && arguments[1] == "get-url" && arguments[2] == argument
                : arguments.Contains(argument))
            ? new CommandResult(128, [])
            : null;

        var result = await Check();

        // The private marks ask for origin as well and report their own failure; only the line with the remedy counts here.
        Assert.Contains(
            result.Build.Concat(result.Publish),
            text => (text.Contains($"{command} ist fehlgeschlagen") || text.Contains($"{command} --all public ist fehlgeschlagen"))
                && text.Contains("Im Projektordner"));
    }

    [Fact]
    public async Task A_missing_key_file_and_an_empty_public_key_lock_building()
    {
        File.Delete(KeyFile);
        Assert.Contains(KeyFile, Assert.Single((await Check()).Build));
        File.WriteAllBytes(KeyFile, TestKeys.PrivateKey);

        var result = await Check(Options() with { PublicKey = string.Empty });

        Assert.Contains("UpdateProduct.cs", Assert.Single(result.Build));
        Assert.Equal(StepState.Failed, _states[^1]);
    }

    [Fact]
    public async Task Version_changelog_and_branch_lock_building()
    {
        _repo.Git("checkout", "-q", "-b", "feature");

        var result = await Check(Options() with { Version = new AppVersion(0, 3, 0), UnreleasedBlock = "Unreleased\r\nNew\r\n" });

        Assert.Contains(result.Build, problem => problem.Contains("größer als 0.3.0"));
        Assert.Contains(result.Build, problem => problem.Contains("keinen Eintrag"));
        Assert.Contains(result.Build, problem => problem.Contains("nur von main"));
        Assert.Equal(3, result.Build.Count);
    }

    [Fact]
    public async Task A_changed_changelog_is_allowed_other_changes_are_not()
    {
        _repo.Write("Readme/Changelog.txt", ChangelogText + "- b\r\n");
        Assert.Empty((await Check()).Build);
        _repo.Write("src/A.cs", "// changed\n");

        Assert.Contains("src/A.cs", Assert.Single((await Check()).Build));
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("deleted")]
    [InlineData("staged")]
    public async Task A_changed_tracked_private_file_does_not_lock(string change)
    {
        ChangePrivateFile(change);

        Assert.Empty((await Check()).Build);
    }

    private void ChangePrivateFile(string change)
    {
        var file = Path.Combine(_repo.Root, "docs", "spec.md");
        if (change == "deleted")
        {
            File.Delete(file);
            return;
        }

        File.WriteAllText(file, "private, changed\n");
        if (change == "staged")
        {
            _repo.Git("add", "docs/spec.md");
        }
    }

    [Fact]
    public async Task A_private_file_moved_to_a_public_folder_locks_building()
    {
        _repo.Git("mv", "docs/spec.md", "src/spec.md");

        Assert.Contains("src/spec.md", Assert.Single((await Check()).Build));
    }

    [Fact]
    public async Task A_changed_version_file_is_explained()
    {
        _repo.Write("Directory.Build.props", Props + "<!-- left over -->\n");

        var problem = Assert.Single((await Check()).Build);

        Assert.Contains("abgebrochenen Lauf", problem);
        Assert.Contains("git restore Directory.Build.props Readme/Changelog.txt", problem);
        Assert.Contains("Changelog verloren", problem);
    }

    [Theory]
    [InlineData("src/New.cs", true)]
    [InlineData("locales/fr.json", true)]
    [InlineData("Neuer Ordner/x.txt", true)]
    [InlineData("docs/neu.md", false)]
    [InlineData("Wissensbasis/Neue Übersicht.md", false)]
    [InlineData("release-output/0.4.0/x.zip", false)]
    public async Task An_untracked_file_is_named(string file, bool reported)
    {
        _repo.Write(file, "new");

        var result = await Check();

        if (reported)
        {
            Assert.Contains($"Nicht in Git: {file}.", Assert.Single(result.Build));
        }
        else
        {
            Assert.Empty(result.Build);
        }
    }

    [Fact]
    public async Task An_unknown_root_entry_is_reported_once()
    {
        _repo.Write("Neues.txt", "?");
        _repo.Commit("notes");

        Assert.Contains("RootEntries.cs", Assert.Single((await Check()).Build));
    }

    [Theory]
    [InlineData("status")]
    [InlineData("--show-current")]
    [InlineData("write-tree")]
    public async Task A_failing_git_call_locks_building(string argument)
    {
        Fail(argument);

        Assert.NotEmpty((await Check()).Build);
    }

    [Fact]
    public async Task Unreadable_private_marks_lock_both()
    {
        Publish(PublicCommitObject("Release v0.2.0"));
        Fail("user.email");

        var result = await Check();

        Assert.Single(result.Build);
        Assert.NotEmpty(result.Publish);
    }

    [Fact]
    public async Task A_git_that_cannot_start_is_a_problem()
    {
        _runner.Respond = (program, _) => program == "git" ? throw new Win32Exception(2) : null;

        var result = await Check();

        Assert.NotEmpty(result.Build);
        Assert.NotEmpty(result.Publish);
    }

    [Fact]
    public async Task The_test_feed_needs_only_key_and_version()
    {
        var feed = Options() with { LocalFeedFolder = _dir.File("feed"), GhPath = null, Version = new AppVersion(0, 1, 0) };

        var result = await Check(feed);

        Assert.Empty(result.Build);
        Assert.Empty(result.Publish);
        Assert.Empty(_runner.Calls);
    }

    [Theory]
    [InlineData("release-output")]
    [InlineData("release-output/feed")]
    [InlineData("RELEASE-OUTPUT/0.4.0-feed")]
    [InlineData("")]
    [InlineData("..")]
    public async Task The_test_feed_refuses_a_folder_in_or_around_the_release_output(string relative)
    {
        var result = await Check(Options() with { LocalFeedFolder = Path.Combine(_repo.Root, relative) });

        Assert.Contains("Der Feed-Ordner", Assert.Single(result.Build));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task The_test_feed_asks_for_a_folder_when_none_is_given(string folder)
    {
        var result = await Check(Options() with { LocalFeedFolder = folder });

        Assert.Contains("Kein Feed-Ordner angegeben", Assert.Single(result.Build));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_tool_older_than_its_sources_locks_building(bool localFeed)
    {
        const string Source = "tools/TotalWarModTool.Release/App.cs";
        _repo.Write(Source, "// source");
        _repo.Commit("tool");
        var written = File.GetLastWriteTimeUtc(Path.Combine(_repo.Root, Source));
        var options = Options() with { LocalFeedFolder = localFeed ? _dir.File("feed") : null };

        Assert.Empty((await Check(options with { ToolBuiltUtc = written })).Build);
        var problem = Assert.Single((await Check(options with { ToolBuiltUtc = written.AddSeconds(-1) })).Build);

        Assert.Contains(Source, problem);
        Assert.Contains("schließen, build-release-tool.bat ausführen und neu starten", problem);
    }

    [Fact]
    public async Task Remedies_in_compiled_files_say_that_the_tool_has_to_be_built_again()
    {
        const string Rebuild = "Dann committen, das Werkzeug schließen, build-release-tool.bat ausführen und neu starten.";
        _repo.Write("Neues.txt", "?");
        _repo.Commit("notes");

        var result = await Check(Options() with { PublicKey = string.Empty, PublicRepository = string.Empty });

        Assert.Equal(2, result.Build.Count);
        Assert.All(result.Build, problem => Assert.EndsWith(Rebuild, problem));
        Assert.EndsWith(Rebuild, Assert.Single(result.Publish));
    }

    [Fact]
    public async Task A_cancelled_check_does_not_leave_the_step_running()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Check(cancellation: new CancellationToken(canceled: true)));

        Assert.Equal([StepState.Running, StepState.Waiting], _states);
    }
}
