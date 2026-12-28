namespace TotalWarModTool.Release.Tests;

/// <summary>
/// A signed run in a real repository with two bare ones: origin stands for the private repository, public for the public one. git is real,
/// dotnet and gh are faked.
/// </summary>
public abstract class ReleaseRunPublishTestBase : ReleaseChecksTestBase
{
    protected const string Changelog040 = "Unreleased\r\nNew\r\n- umlauts äöü\r\n";

    protected const string GhPath = @"C:\Program Files\GitHub CLI\gh.exe";

    protected readonly List<(ReleaseStep Step, StepState State)> _steps = [];

    protected ReleaseRunPublishTestBase()
    {
        Directory.CreateDirectory(Private);
        _repo.Git("init", "-q", "--bare", "-b", "main", Private);
        _repo.Git("remote", "set-url", "origin", Private);
        _repo.Write("Readme/Changelog.txt", Changelog040);
        _repo.Commit("changelog");
        _runner.GitFolders = [_repo.Root, _dir.Path];

        // The built app knows both keys of the options; the spare one is that of the base class.
        _runner.AppKeys = [TestKeys.PublicKey, "a spare key"];
    }

    protected string Private => Path.Combine(_dir.Path, "alice", "private-repo.git");

    protected string ChangelogFile => Path.Combine(_repo.Root, "Readme", "Changelog.txt");

    protected string PropsFile => Path.Combine(_repo.Root, "Directory.Build.props");

    protected string Output(string version = "0.4.0") => Path.Combine(_repo.Root, "release-output", version);

    protected ReleaseRun NewRun(string version = "0.4.0", Func<ReleaseOptions, ReleaseOptions>? change = null)
    {
        var options = Options() with
        {
            Version = TotalWarModTool.Updates.AppVersion.TryParse(version, out var parsed) ? parsed : throw new ArgumentException(version),
            UnreleasedBlock = Changelog.UnreleasedBlock(File.ReadAllText(ChangelogFile)),
            PublicKey = TestKeys.PublicKey,
            GhPath = GhPath,
        };
        var run = new ReleaseRun(change?.Invoke(options) ?? options, _runner);
        run.Log += _log.Add;
        run.StepChanged += (step, state) => _steps.Add((step, state));
        return run;
    }

    // Calls and log are emptied: the tests look at publishing only.
    protected async Task<ReleaseRun> SignedRun(string version = "0.4.0", Func<ReleaseOptions, ReleaseOptions>? change = null)
    {
        var run = NewRun(version, change);
        Assert.True(await run.BuildAsync(CancellationToken.None), string.Join('\n', _log));
        Assert.Equal(SignResult.Ok, run.Sign(TestKeys.Password));
        _runner.Calls.Clear();
        _log.Clear();
        _steps.Clear();
        return run;
    }

    // A new entry, committed, for the release after the first one.
    protected void AddEntry(string entry)
    {
        var text = File.ReadAllText(ChangelogFile);
        var released = text.IndexOf("v0.", StringComparison.Ordinal);
        _repo.Write("Readme/Changelog.txt", $"Unreleased\r\nNew\r\n- {entry}\r\n\r\n{text[released..]}");
        _repo.Commit("entry");
    }

    protected string Head() => _repo.Git("rev-parse", "HEAD")[0];

    protected IReadOnlyList<string> Refs(string repository) => _repo.Git("-C", repository, "for-each-ref", "--format=%(refname) %(objectname)");

    protected IReadOnlyList<string> LocalPublicRefs() => _repo.Git("for-each-ref", "--format=%(refname)", "refs/heads/public", "refs/tags");

    protected IReadOnlyList<string> Status() => _repo.Git("status", "--porcelain");

    private protected IEnumerable<FakeCall> Gh => _runner.Calls.Where(call => call.Program == GhPath && call.Arguments[0] == "release");

    private protected IEnumerable<FakeCall> Pushes => _runner.Calls.Where(call => call.Program == "git" && call.Arguments[0] == "push");

    // The commands the log asks the user to run.
    protected List<string> Listed() =>
        _log.Where(line => line.StartsWith("  git ", StringComparison.Ordinal) || line.StartsWith("  & ", StringComparison.Ordinal))
            .Select(line => line[2..])
            .ToList();

    // Runs the action when the call is made; the call itself goes its normal way.
    protected void When(string argument, Action action) => _runner.Respond = (_, arguments) =>
    {
        if (arguments.Contains(argument))
        {
            action();
        }

        return null;
    };

    // Runs the action when git is asked for the command, once; the call itself goes its normal way.
    protected void Before(string command, Action action)
    {
        var done = false;
        _runner.Respond = (program, arguments) =>
        {
            if (!done && program == "git" && arguments[0] == command)
            {
                done = true;
                action();
            }

            return null;
        };
    }

    protected void AssertStartedOver(PublishResult result)
    {
        Assert.Equal(PublishResult.StartOver, result);
        Assert.Empty(LocalPublicRefs());
        Assert.Empty(Refs(Bare));
        Assert.Empty(Pushes);
        Assert.DoesNotContain(_runner.Calls, call => call.Program == "git" && call.Arguments[0] == "commit");
        Assert.Contains("0.3.0", File.ReadAllText(PropsFile));
    }
}
