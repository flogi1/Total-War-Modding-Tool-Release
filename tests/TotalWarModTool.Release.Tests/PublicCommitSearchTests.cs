using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>The search of the public tree for private entries and private marks.</summary>
public sealed class PublicCommitSearchTests : PublicCommitTestBase
{
    [Fact]
    public async Task A_temp_folder_that_cannot_be_deleted_is_named_in_the_log()
    {
        FileStream? held = null;
        FakeCommandRunner runner = null!;
        runner = new FakeCommandRunner(arguments =>
        {
            // Asked after the export: keep one exported file open, so that it can be read but not deleted.
            if (arguments.Contains("ls-tree") && arguments.Contains("-r"))
            {
                held = new FileStream(Path.Combine(runner.ExportFolders.Single(), "README.md"), FileMode.Open, FileAccess.Read, FileShare.Read);
            }

            return null;
        });
        var log = new List<string>();

        try
        {
            var error = await PublicCommit.CheckHeadAsync(runner, _repo.Root, _marks, log.Add, CancellationToken.None);

            Assert.Null(error);
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runner.ExportFolders.Single()));
            Assert.Single(log, line => line.Contains(folder) && line.Contains("nicht gelöscht"));
        }
        finally
        {
            held?.Dispose();
            var folder = runner.ExportFolders.Single();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task A_clean_head_may_be_published()
    {
        Assert.Null(await Check());
    }

    [Theory]
    [InlineData(@"C:\USERS\Alice\mods", "Benutzerpfad")]
    [InlineData(@"""C:\\users\\ALICE\\mods""", "Benutzerpfad")]
    [InlineData("c:/users/aLiCe/mods", "Benutzerpfad")]
    [InlineData("mail PRIVAT@Example.COM", "Mail-Adresse")]
    [InlineData("\0\u0001 privat@example.com \0", "Mail-Adresse")]
    public async Task A_private_mark_in_a_public_file_stops(string content, string label)
    {
        _repo.Write("src/Über uns.cs", content);
        _repo.Write("docs/notes.md", content);
        _repo.Commit("leak");

        var error = await Check();
        var result = await Create();

        Assert.NotNull(error);
        Assert.Contains("src/Über uns.cs", error);
        Assert.Contains(label, error);
        Assert.DoesNotContain("docs/", error);
        Assert.DoesNotContain("example.com", error, StringComparison.OrdinalIgnoreCase);
        Assert.Null(result.Commit);
        Assert.Equal(error, result.Error);
    }

    [Fact]
    public async Task The_same_marks_in_private_files_do_not_matter()
    {
        _repo.Write("docs/notes.md", @"C:\Users\alice privat@example.com");
        _repo.Write("CLAUDE.md", "Users/alice");
        _repo.Commit("notes");

        Assert.Null(await Check());
    }

    [Fact]
    public async Task A_private_mark_in_a_changed_file_stops_the_commit()
    {
        _repo.Write(Changelog, "fixed C:/Users/alice\n");

        var result = await Create();

        Assert.Null(result.Commit);
        Assert.Contains(Changelog, result.Error);
        Assert.Null(await Check());
    }

    [Theory]
    [InlineData("checkout-index")]
    [InlineData("read-tree")]
    [InlineData("rm")]
    [InlineData("write-tree")]
    [InlineData("ls-tree")]
    public async Task A_failing_search_is_an_error_not_clean(string command)
    {
        var runner = new FakeCommandRunner(arguments => arguments.Contains(command) ? new CommandResult(128, []) : null);

        Assert.NotNull(await Check(runner));
        Assert.Null((await Create(runner)).Commit);
    }

    [Fact]
    public async Task A_missing_object_is_an_error()
    {
        var blob = _repo.Git("rev-parse", "HEAD:src/Über uns.cs")[0];
        var file = Path.Combine(_repo.Root, ".git", "objects", blob[..2], blob[2..]);
        File.SetAttributes(file, FileAttributes.Normal);
        File.Delete(file);

        var error = await Check();
        var result = await Create();

        Assert.Contains("checkout-index", error);
        Assert.Null(result.Commit);
    }

    [Fact]
    public async Task An_export_with_fewer_files_than_the_tree_is_an_error()
    {
        var runner = new FakeCommandRunner(
            arguments => arguments.Contains("ls-tree") && arguments.Contains("-r") ? new CommandResult(0, ["README.md\0missing.txt"]) : null);

        Assert.NotNull(await Check(runner));
    }

    [Fact]
    public async Task Names_that_differ_only_in_case_are_an_error()
    {
        var blob = _repo.Git("rev-parse", "HEAD:README.md")[0];
        _repo.Git("-c", "core.ignorecase=false", "update-index", "--add", "--cacheinfo", $"100644,{blob},src/A.txt");
        _repo.Git("-c", "core.ignorecase=false", "update-index", "--add", "--cacheinfo", $"100644,{blob},src/a.txt");
        _repo.Git("commit", "-q", "-m", "case");

        Assert.NotNull(await Check());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_mark_in_a_UTF16_file_stops(bool byteOrderMark)
    {
        var encoding = new System.Text.UnicodeEncoding(bigEndian: false, byteOrderMark);
        File.WriteAllBytes(Path.Combine(_repo.Root, "src", "wide.reg"), [.. encoding.GetPreamble(), .. encoding.GetBytes(@"C:\Users\alice\x")]);
        _repo.Commit("wide");

        var error = await Check();

        Assert.Contains("src/wide.reg", error);
        Assert.Contains("Benutzerpfad", error);
    }

    [Fact]
    public async Task A_mark_in_a_link_target_stops()
    {
        _repo.Write("target.tmp", "C:/Users/alice/mods");
        var blob = _repo.Git("hash-object", "-w", "target.tmp")[0];
        File.Delete(Path.Combine(_repo.Root, "target.tmp"));
        _repo.Git("update-index", "--add", "--cacheinfo", $"120000,{blob},src/link");
        _repo.Git("commit", "-q", "-m", "link");

        var error = await Check();

        Assert.Contains("src/link", error);
        Assert.Contains("Benutzerpfad", error);
    }

    [Fact]
    public async Task A_mark_in_a_path_name_stops()
    {
        _repo.Write("src/Users/alice/name.txt", "clean");
        _repo.Commit("path");

        Assert.Contains("src/Users/alice/name.txt", await Check());
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("hit")]
    [InlineData("error")]
    public async Task No_temp_folder_is_left(string outcome)
    {
        if (outcome == "hit")
        {
            _repo.Write("src/leak.txt", "Users/alice");
            _repo.Commit("leak");
        }

        var runner = new FakeCommandRunner(
            arguments => outcome == "error" && arguments.Contains("ls-tree") && arguments.Contains("-r") ? new CommandResult(128, []) : null);

        var error = await Check(runner);

        Assert.Equal(outcome == "clean", error is null);
        var folder = Assert.Single(runner.ExportFolders);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task An_unknown_root_entry_stops()
    {
        _repo.Write("Neue Notizen ü.txt", "?");
        _repo.Commit("notes");

        var error = await Check();

        Assert.NotNull(error);
        Assert.Contains("Neue Notizen ü.txt", error);
        Assert.Contains("öffentlich oder privat?", error);
        Assert.Contains("RootEntries.cs", error);
        Assert.Null((await Create()).Commit);
    }

    [Fact]
    public async Task A_private_entry_that_stays_in_the_tree_stops()
    {
        var runner = new FakeCommandRunner(arguments => arguments[0] == "rm" ? new CommandResult(0, []) : null);

        var error = await Check(runner);

        Assert.NotNull(error);
        Assert.Contains("docs", error);
    }
}
