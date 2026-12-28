using System.ComponentModel;
using System.Runtime.CompilerServices;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App.Tests;

public sealed class UpdateLauncherTests : IDisposable
{
    private static readonly AppVersion Installed = new(0, 1, 0);
    private static readonly AppVersion Newer = new(0, 2, 0);

    private readonly TempDir _temp = new();
    private readonly FakeProcessControl _processes = new();
    private readonly FakeAppLog _log = new();
    private readonly List<string> _shown = [];
    private readonly UpdatePaths _paths;
    private PreparedUpdate? _update;

    public UpdateLauncherTests() => _paths = new UpdatePaths(_temp.File("updates"), _temp.File("program"));

    public void Dispose()
    {
        // After a successful start the update is kept until the process ends; its lock file would stay open.
        _update?.Dispose();
        _temp.Dispose();
    }

    [Fact] public void The_updater_starts_from_the_staging_folder_with_the_whole_contract()
    {
        Start();

        var (exe, args) = Assert.Single(_processes.Started);
        Assert.Equal(Path.Combine(_temp.File("staging"), "TotalWarModTool.exe"), exe);
        Assert.Equal(
        [
            "--apply-update", "--protocol", "1", "--target", _temp.File("program"), "--wait-pid", Environment.ProcessId.ToString(),
            "--from-version", "0.1.0", "--to-version", "0.2.0", "--lang", "de",
        ], args);
        Assert.True(File.Exists(_paths.AttemptFile(Newer)));
        Assert.True(UpdateLock.IsHeld(_paths));
        Assert.Empty(_shown);
        Assert.Empty(_log.Errors);
        Assert.Empty(_log.Warnings);
        AssertLogged("The updater", "0.2.0", "1001");
    }

    [Fact] public void After_a_successful_start_the_garbage_collector_does_not_release_the_lock()
    {
        var update = StartAndForget();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.True(UpdateLock.IsHeld(_paths));
        Assert.True(update.TryGetTarget(out _update));
    }

    [Fact] public void If_the_updater_does_not_start_the_old_version_comes_back_with_the_reason()
    {
        var lockHeldAtRestart = true;
        _processes.OnStart = attempt =>
        {
            if (attempt == 1)
            {
                throw new Win32Exception("blocked");
            }

            lockHeldAtRestart = UpdateLock.IsHeld(_paths);
        };

        Start();

        Assert.Equal(2, _processes.Started.Count);
        var (exe, args) = _processes.Started[1];
        Assert.Equal(Path.Combine(_temp.File("program"), "TotalWarModTool.exe"), exe);
        Assert.Equal(["--update-failed", "0.2.0", "--update-reason", "start-failed"], args);
        Assert.False(lockHeldAtRestart);
        Assert.False(UpdateLock.IsHeld(_paths));
        Assert.Empty(_shown);
        Assert.Single(_log.Errors);
        AssertLogged("The old version", "0.2.0", "1002");
        // The restarted app removes it.
        Assert.True(File.Exists(_paths.AttemptFile(Newer)));
    }

    [Fact] public void If_nothing_can_be_started_the_user_is_told()
    {
        _processes.OnStart = attempt => throw new Win32Exception(attempt == 1 ? "first reason" : "second reason");

        Start();

        Assert.Equal(["first reason"], _shown);
        Assert.False(File.Exists(_paths.AttemptFile(Newer)));
        Assert.False(UpdateLock.IsHeld(_paths));
        Assert.Equal(2, _log.Errors.Count);
        Assert.Empty(_log.Infos);
    }

    [Fact] public void A_message_that_cannot_be_shown_is_only_logged()
    {
        _processes.OnStart = _ => throw new Win32Exception("blocked");

        Launcher().Start(Prepared(), "de", _ => throw new InvalidOperationException("no window"));

        Assert.False(File.Exists(_paths.AttemptFile(Newer)));
        Assert.Equal(3, _log.Errors.Count);
    }

    [Fact] public void An_attempt_file_that_cannot_be_written_does_not_stop_the_update()
    {
        Directory.CreateDirectory(_paths.AttemptFile(Newer));

        Start();

        Assert.Single(_processes.Started);
        Assert.True(UpdateLock.IsHeld(_paths));
        Assert.Single(_log.Warnings);
    }

    // The only evidence there is when the started program dies before it can write a line itself.
    private void AssertLogged(string program, string version, string processId)
    {
        var line = Assert.Single(_log.Infos);
        Assert.StartsWith(program, line);
        Assert.Contains(version, line);
        Assert.Contains(processId, line);
    }

    private UpdateLauncher Launcher() => new(_paths, Installed, _processes, _log);

    private PreparedUpdate Prepared() => _update = new PreparedUpdate(Newer, _temp.File("staging"), UpdateLock.TryAcquire(_paths)!);

    private void Start() => Launcher().Start(Prepared(), "de", _shown.Add);

    /// <summary>Its own method, so that no local of the test keeps the update alive.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference<PreparedUpdate> StartAndForget()
    {
        Start();
        var update = new WeakReference<PreparedUpdate>(_update!);
        _update = null;
        return update;
    }
}
