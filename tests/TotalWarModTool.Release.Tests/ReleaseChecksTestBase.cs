using System.ComponentModel;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>A real git repository and a bare one in a temp folder that stands in for the public repository; gh is never started.</summary>
public abstract class ReleaseChecksTestBase : IDisposable
{
    protected const string Props = "<Project><PropertyGroup><Version>0.3.0</Version></PropertyGroup></Project>\n";

    protected const string ChangelogText = "Unreleased\r\nNew\r\n- a\r\n";

    protected const string PublicRepository = "alice/public-tool";

    protected const string PrivateUrl = "https://github.com/alice/private-repo.git";

    protected const string PushSetting = "remote.public.push";

    protected const string PushRefspec = "refs/heads/public:refs/heads/main";

    private protected readonly GitRepo _repo = new();

    protected readonly TempDir _dir = new();

    private protected readonly FakeCommandRunner _runner = new();

    protected readonly List<string> _log = [];

    protected readonly List<StepState> _states = [];

    protected ReleaseChecksTestBase()
    {
        Directory.CreateDirectory(Bare);
        _repo.Git("init", "-q", "--bare", "-b", "main", Bare);
        _repo.Git("remote", "add", "origin", PrivateUrl);
        _repo.Git("remote", "add", "public", Bare);
        _repo.Git("config", PushSetting, PushRefspec);
        _repo.Write(".gitignore", "release-output/\n");
        _repo.Write("Directory.Build.props", Props);
        _repo.Write("Readme/Changelog.txt", ChangelogText);
        _repo.Write("src/A.cs", "// public\n");
        _repo.Write("docs/spec.md", "private\n");
        _repo.Commit("init");
        File.WriteAllBytes(KeyFile, TestKeys.PrivateKey);
    }

    public void Dispose()
    {
        _repo.Dispose();
        if (Directory.Exists(Bare))
        {
            foreach (var file in Directory.EnumerateFiles(Bare, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
        }

        _dir.Dispose();
    }

    // Its last two folders read as "owner/name", so that it passes as the public repository.
    protected string Bare => Path.Combine(_dir.Path, "alice", "public-tool.git");

    protected string KeyFile => _dir.File("release-key.p8");

    protected ReleaseOptions Options() => new(
        new ReleasePaths(_repo.Root),
        new AppVersion(0, 4, 0),
        Changelog.UnreleasedBlock(ChangelogText),
        null,
        new DateOnly(2026, 9, 27),
        KeyFile,
        "a public key",
        "a spare key",
        PublicRepository,
        @"C:\gh\gh.exe",
        @"C:\Users\alice",
        DateTime.MaxValue);

    protected Task<CheckResult> Check(ReleaseOptions? options = null, CancellationToken cancellation = default)
    {
        var run = new ReleaseRun(options ?? Options(), _runner);
        run.Log += _log.Add;
        run.StepChanged += (_, state) => _states.Add(state);
        return run.CheckAsync(cancellation);
    }

    protected bool Called(string argument) => _runner.Calls.Any(call => call.Arguments.Contains(argument));

    protected void Fail(string argument, int exitCode = 128) =>
        _runner.Respond = (_, arguments) => arguments.Contains(argument) ? new CommandResult(exitCode, []) : null;

    // A commit with the public identity and only public files, without history in common with main.
    protected string PublicCommitObject(string message)
    {
        _repo.Git("read-tree", "HEAD");
        _repo.Git("rm", "-r", "-q", "--cached", "docs");
        var tree = _repo.Git("write-tree")[0];
        _repo.Git("read-tree", "HEAD");
        return _repo.Git(
            "-c", $"user.name={ReleaseProduct.PublicName}", "-c", $"user.email={ReleaseProduct.PublicEmail}", "commit-tree", tree, "-m", message)[0];
    }

    protected void Publish(string commit, string branch = "main") => _repo.Git("push", "-q", Bare, $"{commit}:refs/heads/{branch}");
}
