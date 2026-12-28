namespace TotalWarModTool.Release.Tests;

public sealed class PrivateMarksTests : IDisposable
{
    private const string Profile = @"C:\Users\alice";

    private readonly GitRepo _repo = new();

    private readonly List<string> _log = [];

    public PrivateMarksTests()
    {
        _repo.Write("README.md", "hello");
        _repo.Commit("init");
    }

    public void Dispose() => _repo.Dispose();

    private Task<PrivateMarks> Read(ICommandRunner? runner = null, string profile = Profile) =>
        PrivateMarks.ReadAsync(runner ?? _repo.Runner, _repo.Root, profile, _log.Add, CancellationToken.None);

    private static FakeCommandRunner Answering(string command, CommandResult result) =>
        new(arguments => arguments[0] == command ? result : null);

    [Fact]
    public async Task Source_holds_the_user_folder_and_the_address_and_the_package_more()
    {
        _repo.Git("remote", "add", "origin", "https://github.com/alice/secret-tool.git");
        var head = _repo.Git("rev-parse", "HEAD")[0];

        var marks = await Read();

        Assert.Equal(
            [@"Users\alice", @"Users\\alice", "Users/alice", "privat@example.com", "alice/secret-tool"], marks.Source.Select(mark => mark.Text));
        Assert.Equal([false, false, false, false, true], marks.Source.Select(mark => mark.WholeName));
        Assert.Equal(marks.Source, marks.Package.Take(marks.Source.Count));
        var added = Assert.Single(marks.Package.Skip(marks.Source.Count));
        Assert.Equal((head, false), (added.Text, added.WholeName));
    }

    [Fact]
    public async Task The_log_never_gets_the_address_or_the_repository()
    {
        _repo.Git("remote", "add", "origin", "https://github.com/alice/secret-tool.git");

        await Read();

        Assert.DoesNotContain(_log, line => line.Contains("privat@example.com") || line.Contains("secret-tool"));
    }

    [Fact]
    public async Task No_mail_address_gives_no_mark()
    {
        _repo.Git("config", "user.email", "");
        var empty = await Read();
        var unset = await Read(Answering("config", new CommandResult(1, [])));

        Assert.DoesNotContain(empty.Package, mark => mark.Text.Contains('@'));
        Assert.Equal(3, empty.Source.Count);
        Assert.Equal(3, unset.Source.Count);
    }

    // The address of the public commits is in the sources of this tool and in every public commit.
    [Theory]
    [InlineData(ReleaseProduct.PublicEmail)]
    [InlineData("152910095+FLOGI1@Users.NoReply.GitHub.com")]
    public async Task The_public_address_is_not_a_private_mark(string address)
    {
        _repo.Git("config", "user.email", address);

        var marks = await Read();

        Assert.Equal(3, marks.Source.Count);
        Assert.DoesNotContain(marks.Package, mark => mark.Text.Contains('@'));
    }

    [Fact]
    public async Task Without_origin_there_is_no_repository_mark()
    {
        var marks = await Read();

        Assert.DoesNotContain(marks.Package, mark => mark.WholeName);
        Assert.Equal(marks.Source.Count + 1, marks.Package.Count);
    }

    [Theory]
    [InlineData("config", 128)]
    [InlineData("remote", 128)]
    [InlineData("rev-parse", 128)]
    public async Task A_failing_git_is_an_error(string command, int exitCode)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(Answering(command, new CommandResult(exitCode, []))));
    }

    [Fact]
    public async Task A_missing_git_is_an_error()
    {
        var runner = new FakeCommandRunner(_ => throw new System.ComponentModel.Win32Exception(2));

        await Assert.ThrowsAsync<InvalidDataException>(() => Read(runner));
    }

    [Fact]
    public async Task An_origin_without_two_parts_is_an_error()
    {
        _repo.Git("remote", "add", "origin", "https://github.com/alice");

        await Assert.ThrowsAsync<InvalidDataException>(() => Read());
    }

    [Theory]
    [InlineData(@"C:\alice")]
    [InlineData("")]
    public async Task A_profile_path_without_two_folders_is_an_error(string profile)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(profile: profile));
    }

    [Fact]
    public async Task A_trailing_separator_of_the_profile_path_does_not_matter()
    {
        var marks = await Read(profile: @"C:\Users\alice\");

        Assert.Equal(@"Users\alice", marks.Source[0].Text);
    }

    [Theory]
    [InlineData("https://github.com/a/b.git", "a/b")]
    [InlineData("https://github.com/a/b", "a/b")]
    [InlineData("https://github.com/a/b/", "a/b")]
    [InlineData("git@github.com:a/b.git", "a/b")]
    [InlineData("ssh://git@github.com:22/a/b.git", "a/b")]
    [InlineData(@"C:\temp\a\b.git", "a/b")]
    [InlineData("file:///C:/temp/a/b.git", "a/b")]
    [InlineData("x", null)]
    [InlineData("https://github.com/a", null)]
    [InlineData("git@github.com:b.git", null)]
    [InlineData(@"C:\b.git", null)]
    [InlineData("", null)]
    public void RepositoryOf_reads_owner_and_name(string url, string? expected)
    {
        Assert.Equal(expected, PrivateMarks.RepositoryOf(url));
    }
}
