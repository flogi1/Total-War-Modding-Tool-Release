using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>A real git repository in a temp folder with public and private files (git has to be installed, as for every release).</summary>
public abstract class PublicCommitTestBase : IDisposable
{
    protected const string Props = "Directory.Build.props";

    protected const string Changelog = "Readme/Changelog.txt";

    protected static readonly AppVersion V040 = new(0, 4, 0);

    protected static readonly string Identity = $"{ReleaseProduct.PublicName} <{ReleaseProduct.PublicEmail}>";

    private protected readonly GitRepo _repo = new();

    protected readonly PrivateMarks _marks;

    protected PublicCommitTestBase()
    {
        _repo.Write("README.md", "hello\n");
        _repo.Write(Props, "0.3.0\n");
        _repo.Write(Changelog, "old\n");
        _repo.Write("src/Über uns.cs", "// public\n");
        _repo.Write("docs/spec.md", "secret\n");
        _repo.Write("Wissensbasis/Übersicht.md", "secret\n");
        _repo.Write("Backlog.txt", "secret\n");
        _repo.Write("CLAUDE.md", "secret\n");
        _repo.Commit("init");
        _marks = PrivateMarks.ReadAsync(_repo.Runner, _repo.Root, @"C:\Users\alice", _ => { }, CancellationToken.None).GetAwaiter().GetResult();
    }

    public void Dispose() => _repo.Dispose();

    protected Task<PublicCommitResult> Create(ICommandRunner? runner = null, string? published = null) =>
        PublicCommit.CreateAsync(runner ?? _repo.Runner, _repo.Root, V040, [Props, Changelog], published, _marks, _ => { }, CancellationToken.None);

    protected Task<PublicParent> CheckParent(string? published = null, ICommandRunner? runner = null, PrivateMarks? marks = null) =>
        PublicCommit.CheckParentAsync(runner ?? _repo.Runner, _repo.Root, published, marks ?? _marks, _ => { }, CancellationToken.None);

    protected Task<string?> Check(ICommandRunner? runner = null) =>
        PublicCommit.CheckHeadAsync(runner ?? _repo.Runner, _repo.Root, _marks, _ => { }, CancellationToken.None);

    protected string[] Parents(string commit) => _repo.Git("rev-list", "--parents", "-n", "1", commit)[0].Split(' ')[1..];

    protected IReadOnlyList<string> Files(string commit) =>
        _repo.Git("ls-tree", "-r", "-z", "--name-only", commit).SelectMany(line => line.Split('\0', StringSplitOptions.RemoveEmptyEntries)).ToList();

    // A tree that holds only README.md: the tree of the only commit of an orphan branch.
    protected string ReadmeTree()
    {
        _repo.Git("checkout", "-q", "--orphan", "readme");
        _repo.Git("rm", "-r", "-q", "--cached", ".");
        _repo.Git("add", "README.md");
        _repo.Git("commit", "-q", "-m", "readme only");
        var tree = _repo.Git("rev-parse", "HEAD^{tree}")[0];
        _repo.Git("checkout", "-q", "-f", "main");
        _repo.Git("branch", "-q", "-D", "readme");
        Assert.Equal(["README.md"], Files(tree));
        return tree;
    }

    protected void PublishLocally(string commit) => _repo.Git("update-ref", "refs/heads/public", commit);

    // A commit with the public identity unless told otherwise.
    protected string Commit(string tree, string message, string? parent = null, string? email = null)
    {
        string[] arguments =
        [
            "-c", $"user.name={ReleaseProduct.PublicName}", "-c", $"user.email={email ?? ReleaseProduct.PublicEmail}",
            "commit-tree", tree, "-m", message,
        ];
        return _repo.Git(parent is null ? arguments : [.. arguments, "-p", parent])[0];
    }

    protected async Task<string> PublicTree() => $"{(await Create()).Commit}^{{tree}}";

    protected async Task AssertForeignPublicBranch()
    {
        var result = await Create();

        Assert.Null(result.Commit);
        Assert.Contains("git log public", result.Error);
    }
}
