using System.Collections.Concurrent;
using System.ComponentModel;
using static TotalWarModTool.Updates.Tests.InstallationFixture;

namespace TotalWarModTool.Updates.Tests;

public sealed class UpdateRunnerTests : IDisposable
{
    private const int WaitPid = 42;
    private const int WindowPid = 7;
    private const int NewPid = FakeProcessControl.FirstPid;

    private static readonly string[] Applied = ["--update-applied", "1.2.0", "--update-from", "1.1.0"];

    private readonly InstallationFixture _it = new();
    private readonly FakeProcessControl _processes = new();
    private readonly FakeRunnerUi _ui = new();
    private readonly FakeDelay _delay = new();
    private readonly SortedDictionary<string, string> _old;

    public UpdateRunnerTests()
    {
        _old = Snapshot(_it.Program);
    }

    public void Dispose() => _it.Dispose();

    [Fact]
    public async Task A_successful_run_swaps_starts_the_new_version_and_waits_for_its_signal()
    {
        var heldAtStart = false;
        _processes.OnStartNew = _ => heldAtStart = UpdateLock.IsHeld(_it.Paths);
        _delay.During = call =>
        {
            if (call == 3)
            {
                Signal(NewPid);
            }
        };

        Assert.Equal(ApplyOutcome.Applied, await RunAsync());

        AssertNewVersionInPlace();
        AssertStarted(Applied);
        Assert.Equal([UpdateRunnerPhase.Swapping, UpdateRunnerPhase.Starting, UpdateRunnerPhase.Checking], _ui.Phases);
        Assert.Equal(3, _delay.Calls);
        Assert.Equal([_it.Program], _processes.SearchedFolders);
        Assert.True(heldAtStart);
        Assert.Empty(_processes.Killed);
        Assert.Empty(_it.Log.Warnings);
        Assert.Empty(_it.Log.Errors);
    }

    [Fact]
    public async Task The_question_comes_after_sixty_seconds_and_again_after_sixty_more()
    {
        _processes.InFolder.Add(WindowPid);
        var callsAtQuestions = new List<int>();
        _ui.Answer = () =>
        {
            callsAtQuestions.Add(_delay.Calls);
            return callsAtQuestions.Count < 2;
        };

        Assert.Equal(ApplyOutcome.Cancelled, await RunAsync());

        Assert.Equal([120, 240], callsAtQuestions);
        Assert.Equal([1, 1], _ui.Questions);
        Assert.Equal([UpdateRunnerPhase.Waiting], _ui.Phases);
        AssertOldVersionInPlace();
        AssertStarted(Cancelled("cancelled"));
    }

    [Fact]
    public async Task The_calling_app_and_the_other_windows_are_counted_once_each()
    {
        // The calling app is found in the folder as well.
        _processes.InFolder.AddRange([WaitPid, WindowPid]);
        _processes.Running.Add(WaitPid);
        _ui.Answer = () => false;
        await RunAsync();
        Assert.Equal([2], _ui.Questions);

        // Its program file has another name, for example, so that it is not found there.
        _processes.InFolder.Remove(WaitPid);
        await RunAsync();
        Assert.Equal([2, 2], _ui.Questions);
        AssertStarted(Cancelled("cancelled"), Cancelled("cancelled"));
    }

    [Fact]
    public async Task A_stranger_with_the_number_of_the_ended_app_is_no_window()
    {
        _processes.InFolder.Add(WindowPid);
        _processes.Running.Add(WaitPid);
        _processes.OnStartNew = Signal;
        _delay.During = call =>
        {
            if (call == 1)
            {
                _processes.Running.Remove(WaitPid);
            }
            else
            {
                _processes.Running.Add(WaitPid);
                _processes.InFolder.Clear();
            }
        };

        Assert.Equal(ApplyOutcome.Applied, await RunAsync());

        Assert.Equal(2, _delay.Calls);
        AssertStarted(Applied);
    }

    [Fact]
    public async Task A_lock_that_is_free_after_three_polls_does_not_stop_the_update()
    {
        using var other = UpdateLock.TryAcquire(_it.Paths)!;
        _delay.During = call =>
        {
            if (call == 3)
            {
                other.Dispose();
            }
        };
        _processes.OnStartNew = Signal;

        Assert.Equal(ApplyOutcome.Applied, await RunAsync());

        Assert.Equal(3, _delay.Calls);
        AssertNewVersionInPlace();
        AssertStarted(Applied);
    }

    [Fact]
    public async Task Behind_another_update_it_asks_and_a_no_starts_nothing()
    {
        using var other = UpdateLock.TryAcquire(_it.Paths);
        _ui.Answer = () => false;

        Assert.Equal(ApplyOutcome.Cancelled, await Runner().RunAsync(_ui, CancellationToken.None));

        Assert.Equal([0], _ui.Questions);
        Assert.Equal(120, _delay.Calls);
        Assert.Empty(_processes.Started);
        AssertOldVersionInPlace();
        Assert.True(UpdateLock.IsHeld(_it.Paths));
    }

    [Fact]
    public async Task Behind_another_update_cancelling_starts_nothing()
    {
        using var other = UpdateLock.TryAcquire(_it.Paths);
        using var cancellation = new CancellationTokenSource();
        _delay.During = _ => cancellation.Cancel();

        Assert.Equal(ApplyOutcome.Cancelled, await Runner().RunAsync(_ui, cancellation.Token));

        // The calling app has ended, so the lock belongs to somebody else: no waiting.
        Assert.Equal(1, _delay.Calls);
        Assert.Empty(_processes.Started);
        AssertOldVersionInPlace();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task If_the_lock_became_free_just_before_the_waiting_ends_the_old_version_is_started(bool byAnswer)
    {
        using var other = UpdateLock.TryAcquire(_it.Paths)!;
        using var cancellation = new CancellationTokenSource();
        if (byAnswer)
        {
            _ui.Answer = () =>
            {
                other.Dispose();
                return false;
            };
        }
        else
        {
            _delay.During = _ =>
            {
                other.Dispose();
                cancellation.Cancel();
            };
        }

        Assert.Equal(ApplyOutcome.Cancelled, await RunAsync(cancellation: cancellation.Token));

        AssertOldVersionInPlace();
        AssertStarted(Cancelled("cancelled"));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    // Windows can report the end of a process shortly before it closes its files.
    [InlineData(false, 1)]
    public async Task Cancelling_while_the_calling_app_closes_waits_for_its_lock(bool byAnswer, int pollsUntilTheLockIsFree)
    {
        using var ofTheApp = UpdateLock.TryAcquire(_it.Paths)!;
        _processes.Running.Add(WaitPid);
        using var cancellation = new CancellationTokenSource();
        _ui.Answer = () => false;
        var cancelledAt = byAnswer ? 120 : 1;
        _delay.During = call =>
        {
            if (call == cancelledAt && !byAnswer)
            {
                cancellation.Cancel();
            }

            if (call == cancelledAt + 2)
            {
                _processes.Running.Remove(WaitPid);
            }

            if (call == cancelledAt + 2 + pollsUntilTheLockIsFree)
            {
                ofTheApp.Dispose();
            }
        };

        Assert.Equal(ApplyOutcome.Cancelled, await RunAsync(cancellation: cancellation.Token));

        Assert.Equal(cancelledAt + 2 + pollsUntilTheLockIsFree, _delay.Calls);
        AssertOldVersionInPlace();
        AssertStarted(Cancelled("cancelled"));
    }

    [Fact]
    public async Task Cancelling_while_the_calling_app_does_not_close_starts_nothing_after_ten_seconds()
    {
        using var ofTheApp = UpdateLock.TryAcquire(_it.Paths);
        _processes.Running.Add(WaitPid);
        using var cancellation = new CancellationTokenSource();
        _delay.During = _ => cancellation.Cancel();

        Assert.Equal(ApplyOutcome.Cancelled, await Runner().RunAsync(_ui, cancellation.Token));

        Assert.Equal(1 + UpdateRunner.PollsForExit, _delay.Calls);
        Assert.Empty(_processes.Started);
        AssertOldVersionInPlace();
    }

    [Fact]
    public async Task The_lock_is_taken_while_a_window_is_still_open()
    {
        _processes.InFolder.Add(WindowPid);
        _processes.OnStartNew = Signal;
        var held = false;
        _delay.During = _ =>
        {
            held = UpdateLock.IsHeld(_it.Paths);
            _processes.InFolder.Clear();
        };

        Assert.Equal(ApplyOutcome.Applied, await RunAsync());

        Assert.True(held);
        AssertStarted(Applied);
    }

    [Fact]
    public async Task Cancelling_while_the_old_process_still_runs_changes_nothing()
    {
        _processes.Running.Add(WaitPid);
        using var cancellation = new CancellationTokenSource();
        _delay.During = call =>
        {
            if (call == 5)
            {
                cancellation.Cancel();
            }
        };

        Assert.Equal(ApplyOutcome.Cancelled, await RunAsync(cancellation: cancellation.Token));

        Assert.Equal(5, _delay.Calls);
        AssertOldVersionInPlace();
        AssertStarted(Cancelled("cancelled"));
    }

    [Fact]
    public async Task Cancelling_after_the_waiting_but_before_the_swap_changes_nothing()
    {
        using var cancellation = new CancellationTokenSource();

        var outcome = await RunAsync(cancellation: cancellation.Token, canWrite: _ =>
        {
            cancellation.Cancel();
            return true;
        });

        Assert.Equal(ApplyOutcome.Cancelled, outcome);
        Assert.Empty(_ui.Phases);
        AssertOldVersionInPlace();
        AssertStarted(Cancelled("cancelled"));
    }

    [Fact]
    public async Task Cancelling_after_the_swap_has_no_effect()
    {
        using var cancellation = new CancellationTokenSource();
        _processes.OnStartNew = _ => cancellation.Cancel();
        _delay.During = _ => Signal(NewPid);

        Assert.Equal(ApplyOutcome.Applied, await RunAsync(cancellation: cancellation.Token));

        AssertNewVersionInPlace();
        AssertStarted(Applied);
    }

    [Fact]
    public async Task With_administrator_rights_nothing_is_swapped()
    {
        Assert.Equal(ApplyOutcome.Cancelled, await RunAsync(elevated: true));

        AssertOldVersionInPlace();
        AssertStarted(Cancelled("elevated"));
    }

    [Fact]
    public async Task Without_write_access_nothing_is_swapped()
    {
        var asked = new List<string>();

        var outcome = await RunAsync(canWrite: folder =>
        {
            asked.Add(folder);
            return false;
        });

        Assert.Equal(ApplyOutcome.Cancelled, outcome);
        Assert.Equal([_it.Program], asked);
        AssertOldVersionInPlace();
        AssertStarted(Cancelled("not-writable"));
    }

    [Fact]
    public async Task An_error_during_the_swap_starts_the_old_version_with_the_reason()
    {
        var applier = _it.Applier(_ => throw new IOException("disk full"));

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync(applier));

        AssertOldVersionInPlace();
        AssertStarted(Failed("file-error"));
    }

    [Theory]
    [InlineData("foreign-entries")]
    [InlineData("incomplete-backup")]
    [InlineData("no-install-list")]
    public async Task A_refused_swap_starts_the_old_version_with_the_reason(string reason)
    {
        switch (reason)
        {
            case "foreign-entries":
                Write(_it.Program, @"locales\mine.txt", "of the user");
                break;
            case "incomplete-backup":
                Write(_it.Paths.BackupFolder, UpdatePaths.IncompleteMarkerName, "");
                Write(_it.Paths.BackupFolder, Exe, "older");
                break;
            default:
                File.Delete(Path.Combine(_it.Program, UpdateProduct.InstallListName));
                break;
        }

        var before = Snapshot(_it.Program);

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        Assert.Equal(before, Snapshot(_it.Program));
        AssertStarted(Failed(reason));
    }

    [Fact]
    public async Task If_a_failed_swap_cannot_bring_the_old_version_back_nothing_is_started()
    {
        var applier = _it.Applier(_ =>
        {
            File.Delete(Path.Combine(_it.Paths.BackupFolder, "old-only.dll"));
            throw new IOException("disk full");
        });

        Assert.Equal(ApplyOutcome.RollbackFailed, await RunAsync(applier));

        Assert.Empty(_processes.Started);
        // The exception to the rule: neither version is complete, but nothing more can be had from the backup.
        Assert.False(_it.Paths.HasIncompleteBackup());
        Assert.Equal("old", File.ReadAllText(Path.Combine(_it.Program, Exe)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_failed_rollback_the_backup_tells_that_it_holds_parts_of_the_old_version(bool swapFails)
    {
        FileStream? locked = null;
        void Break(Exception error)
        {
            locked ??= LockFile(Path.Combine(_it.Paths.BackupFolder, "old-only.dll"));
            throw error;
        }

        var applier = _it.Applier(_ =>
        {
            if (swapFails)
            {
                Break(new IOException("disk full"));
            }
        });
        _processes.OnStartNew = _ => Break(new Win32Exception(5));
        try
        {
            Assert.Equal(ApplyOutcome.RollbackFailed, await RunAsync(applier));
        }
        finally
        {
            locked?.Dispose();
        }

        Assert.True(_it.Paths.HasIncompleteBackup());
        Assert.False(File.Exists(Path.Combine(_it.Program, Exe)));
    }

    [Fact]
    public async Task A_start_signal_of_another_process_does_not_count()
    {
        _processes.OnStartNew = _ => Signal(4711);
        var callsAtKill = 0;
        _processes.OnKill = pid =>
        {
            callsAtKill = _delay.Calls;
            _processes.Running.Remove(pid);
        };

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        Assert.Equal(180, callsAtKill);
        Assert.Equal(180, _delay.Calls);
        Assert.Equal([NewPid], _processes.Killed);
        AssertOldVersionInPlace();
        AssertStarted(Applied, Failed("no-start-signal"));
        Assert.Equal(
            [UpdateRunnerPhase.Swapping, UpdateRunnerPhase.Starting, UpdateRunnerPhase.Checking, UpdateRunnerPhase.RollingBack], _ui.Phases);
    }

    [Fact]
    public async Task A_start_signal_from_before_the_start_does_not_count()
    {
        // An earlier attempt, whose process had by chance the same number.
        Signal(NewPid);

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        AssertStarted(Applied, Failed("no-start-signal"));
    }

    [Fact]
    public async Task A_signal_in_the_last_poll_still_counts()
    {
        _delay.During = call =>
        {
            if (call == 180)
            {
                Signal(NewPid);
            }
        };

        Assert.Equal(ApplyOutcome.Applied, await RunAsync());

        Assert.Equal(180, _delay.Calls);
        AssertNewVersionInPlace();
        AssertStarted(Applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_version_that_has_already_ended_leads_back_without_waiting(bool withSignal)
    {
        // With a signal: it crashed right after its window was shown. That is no version to leave the user with.
        _processes.OnStartNew = pid =>
        {
            if (withSignal)
            {
                Signal(pid);
            }

            _processes.Running.Remove(pid);
        };

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        Assert.Equal(0, _delay.Calls);
        Assert.Empty(_processes.Killed);
        AssertOldVersionInPlace();
        AssertStarted(Applied, Failed("start-failed"));
    }

    [Fact]
    public async Task A_new_version_that_cannot_be_started_leads_back()
    {
        _processes.OnStartNew = _ => throw new Win32Exception(5);

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        Assert.Equal([UpdateRunnerPhase.Swapping, UpdateRunnerPhase.Starting, UpdateRunnerPhase.RollingBack], _ui.Phases);
        Assert.Empty(_processes.Killed);
        AssertOldVersionInPlace();
        AssertStarted(Applied, Failed("start-failed"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_version_that_does_not_end_is_rolled_back_anyway(bool withError)
    {
        _processes.OnKill = _ =>
        {
            if (withError)
            {
                throw new Win32Exception(5);
            }
        };

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        Assert.Equal(180 + 20, _delay.Calls);
        AssertOldVersionInPlace();
        AssertStarted(Applied, Failed("no-start-signal"));
    }

    [Fact]
    public async Task A_failed_rollback_is_reported_and_nothing_is_started()
    {
        _processes.OnStartNew = _ =>
        {
            File.Delete(Path.Combine(_it.Paths.BackupFolder, "old-only.dll"));
            throw new Win32Exception(5);
        };

        Assert.Equal(ApplyOutcome.RollbackFailed, await RunAsync());

        // Only the attempt with the new version.
        AssertStarted(Applied);
        Assert.Contains(_it.Log.Exceptions, exception => exception is IOException);
        Assert.False(_it.Paths.HasIncompleteBackup());
        AssertNewVersionInPlace();
    }

    [Fact]
    public async Task An_old_version_that_cannot_be_started_does_not_change_the_outcome()
    {
        _processes.OnStartNew = _ => throw new Win32Exception(5);
        _processes.OnStartOld = _ => throw new Win32Exception(5);

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        AssertOldVersionInPlace();
        string[] failed = Failed("start-failed");
        AssertStarted(Applied, failed, failed, failed, failed, failed);
        Assert.Equal(4, _delay.Calls);
        Assert.Equal(2, _it.Log.Errors.Count);
    }

    [Fact]
    public async Task An_old_version_that_is_blocked_for_a_moment_is_started_at_the_third_try()
    {
        // Only the old version gets several tries.
        _processes.OnStartNew = _ => throw new Win32Exception(5);
        _processes.OnStartOld = _ =>
        {
            if (_delay.Calls < 2)
            {
                throw new Win32Exception(5);
            }
        };

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        string[] failed = Failed("start-failed");
        AssertStarted(Applied, failed, failed, failed);
        Assert.Equal(2, _delay.Calls);
        Assert.Single(_it.Log.Errors);
    }

    [Fact]
    public async Task A_display_that_fails_does_not_stop_the_rollback()
    {
        _ui.OnCallback = () => throw new InvalidOperationException("window closed");

        Assert.Equal(ApplyOutcome.RolledBack, await RunAsync());

        AssertOldVersionInPlace();
        AssertStarted(Applied, Failed("no-start-signal"));
    }

    [Fact]
    public async Task An_unexpected_error_frees_the_lock()
    {
        var heldAtStart = false;
        _processes.OnFind = () => throw new InvalidOperationException("surprise");
        _processes.OnStartOld = _ => heldAtStart = UpdateLock.IsHeld(_it.Paths);

        await RunFailsAsync("surprise");

        Assert.True(heldAtStart);
        Assert.False(UpdateLock.IsHeld(_it.Paths));
        AssertOldVersionInPlace();
        // No reason: the old version says that it is unknown.
        AssertStarted(["--update-failed", "1.2.0"]);
    }

    [Fact]
    public async Task An_unexpected_error_behind_another_update_starts_nothing()
    {
        using var other = UpdateLock.TryAcquire(_it.Paths);
        _processes.OnFind = () => throw new InvalidOperationException("surprise");

        await RunFailsAsync("surprise");

        Assert.Equal(0, _delay.Calls);
        Assert.Empty(_processes.Started);
        AssertOldVersionInPlace();
    }

    [Fact]
    public async Task An_unexpected_error_while_the_calling_app_closes_waits_for_its_lock()
    {
        using var ofTheApp = UpdateLock.TryAcquire(_it.Paths)!;
        _processes.Running.Add(WaitPid);
        _processes.OnFind = () => throw new InvalidOperationException("surprise");
        _delay.During = call =>
        {
            if (call == 2)
            {
                _processes.Running.Remove(WaitPid);
                ofTheApp.Dispose();
            }
        };

        await RunFailsAsync("surprise");

        Assert.Equal(2, _delay.Calls);
        AssertStarted(["--update-failed", "1.2.0"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_unexpected_error_is_never_replaced_by_a_later_one(bool withLock)
    {
        // With the lock, only the start of the old version fails. Without it, the question about the calling app fails again.
        using var other = withLock ? null : UpdateLock.TryAcquire(_it.Paths);
        var errors = 0;
        _processes.OnHasExited = () => throw new InvalidOperationException("surprise " + ++errors);
        _processes.OnStartOld = _ => throw new Win32Exception(5);

        await RunFailsAsync("surprise 1");

        Assert.Equal(withLock ? 5 : 0, _processes.Started.Count);
        Assert.Equal(withLock ? 1 : 2, errors);
        Assert.Equal(2, _it.Log.Errors.Count);
        AssertOldVersionInPlace();
    }

    [Fact]
    public void Every_callback_arrives_on_the_calling_thread()
    {
        _processes.InFolder.Add(WindowPid);
        _processes.OnStartNew = Signal;
        _delay.During = call =>
        {
            if (call == 121)
            {
                _processes.InFolder.Clear();
            }
        };
        var threads = new HashSet<int>();
        _ui.OnCallback = () => threads.Add(Environment.CurrentManagedThreadId);

        using var queue = new BlockingCollection<Action>();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new QueueContext(queue));
        try
        {
            var run = Runner().RunAsync(_ui, CancellationToken.None);
            run.ContinueWith(_ => queue.CompleteAdding(), TaskScheduler.Default);
            foreach (var action in queue.GetConsumingEnumerable())
            {
                action();
            }

            Assert.True(run.IsCompletedSuccessfully);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.Single(_ui.Questions);
        Assert.Equal(UpdateRunnerPhase.Checking, _ui.Phases[^1]);
        Assert.Equal([Environment.CurrentManagedThreadId], threads);
    }

    [Theory]
    [InlineData("4711", true)]
    [InlineData("4712", false)]
    [InlineData("", false)]
    [InlineData("47x", false)]
    [InlineData(null, false)]
    public void Only_a_readable_signal_with_the_right_process_counts(string? content, bool expected)
    {
        if (content is not null)
        {
            Write(_it.Paths.VersionFolder(NewVersion), "started.marker", content);
        }

        Assert.Equal(expected, UpdateStartMarker.IsFrom(_it.Paths, NewVersion, 4711));
    }

    [Fact]
    public void A_written_signal_is_read_and_a_locked_one_does_not_count()
    {
        // The folder of the version does not have to exist.
        var version = new AppVersion(9, 0, 0);
        UpdateStartMarker.Write(_it.Paths, version, 4711);

        Assert.True(UpdateStartMarker.IsFrom(_it.Paths, version, 4711));
        using (LockFile(_it.Paths.StartMarker(version)))
        {
            Assert.False(UpdateStartMarker.IsFrom(_it.Paths, version, 4711));
        }
    }

    private static string[] Cancelled(string reason) => ["--update-cancelled", "1.2.0", "--update-reason", reason];

    private static string[] Failed(string reason) => ["--update-failed", "1.2.0", "--update-reason", reason];

    private void Signal(int pid) => UpdateStartMarker.Write(_it.Paths, NewVersion, pid);

    private UpdateRunner Runner(UpdateApplier? applier = null, Func<string, bool>? canWrite = null, bool elevated = false) =>
        new(new ApplyUpdateArguments(1, _it.Program, WaitPid, OldVersion, NewVersion, "de"), _it.Staging, _it.Paths, _it.Log, _processes,
            applier ?? _it.Applier(), _delay.Wait, canWrite ?? (_ => true), elevated);

    /// <summary>However it ends, nobody holds the lock afterwards.</summary>
    private async Task<ApplyOutcome> RunAsync(UpdateApplier? applier = null, CancellationToken cancellation = default,
        Func<string, bool>? canWrite = null, bool elevated = false)
    {
        var outcome = await Runner(applier, canWrite, elevated).RunAsync(_ui, cancellation);
        Assert.False(UpdateLock.IsHeld(_it.Paths));
        return outcome;
    }

    /// <summary>The run ends with this exception, which is also the first one in the log.</summary>
    private async Task RunFailsAsync(string message)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Runner().RunAsync(_ui, CancellationToken.None));
        Assert.Equal(message, error.Message);
        Assert.Same(error, _it.Log.Exceptions[0]);
    }

    /// <summary>All starts in this order, each of them the program in its folder.</summary>
    private void AssertStarted(params string[][] expected)
    {
        Assert.Equal(expected, _processes.Started.Select(start => start.Args.ToArray()));
        Assert.All(_processes.Started, start => Assert.Equal(Path.Combine(_it.Program, Exe), start.Exe));
    }

    private void AssertOldVersionInPlace() => Assert.Equal(_old, Snapshot(_it.Program));

    private void AssertNewVersionInPlace() => Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));

    /// <summary>Like the dispatcher of a window: everything runs on the one thread that empties the queue.</summary>
    private sealed class QueueContext(BlockingCollection<Action> queue) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => queue.Add(() => d(state));
    }
}
