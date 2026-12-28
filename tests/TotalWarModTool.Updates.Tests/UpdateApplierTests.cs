using static TotalWarModTool.Updates.Tests.InstallationFixture;

namespace TotalWarModTool.Updates.Tests;

public sealed class UpdateApplierTests : IDisposable
{
    private readonly InstallationFixture _it = new();

    public void Dispose() => _it.Dispose();

    [Fact]
    public void A_swap_replaces_the_program_and_keeps_the_old_one_as_backup()
    {
        var old = Snapshot(_it.Program);

        _it.Applier().Swap(_it.Staging);

        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));
        Assert.Equal(old, Snapshot(_it.Paths.BackupFolder));
        Assert.Empty(_it.Log.Warnings);
        Assert.Empty(_it.Log.Errors);
    }

    [Fact]
    public void While_files_are_copied_the_backup_is_marked_and_the_program_cannot_start()
    {
        var copied = new List<string>();

        _it.Applier(name =>
        {
            copied.Add(name);
            Assert.True(File.Exists(_it.Marker));
            Assert.False(File.Exists(Path.Combine(_it.Program, Exe)));
        }).Swap(_it.Staging);

        Assert.Equal(4, copied.Count);
        Assert.Equal(Exe, copied[^1]);
        Assert.False(File.Exists(_it.Marker));
    }

    [Fact]
    public async Task The_program_file_is_the_first_to_go()
    {
        File.WriteAllLines(Path.Combine(_it.Program, UpdateProduct.InstallListName), ["old-only.dll", "profiles", Exe]);
        Task swap;
        using (LockFile(Path.Combine(_it.Program, "old-only.dll")))
        {
            // It keeps trying to move the locked file, long enough for a look at the folder.
            var applier = new UpdateApplier(_it.Paths, _it.Log, attempts: int.MaxValue, retryDelay: TimeSpan.FromMilliseconds(1));
            swap = Task.Run(() => applier.Swap(_it.Staging));

            Assert.True(SpinWait.SpinUntil(() => !File.Exists(Path.Combine(_it.Program, Exe)), TimeSpan.FromSeconds(10)));
            Assert.True(File.Exists(_it.Marker));
        }

        await swap;
        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));
    }

    [Fact]
    public void An_error_while_copying_brings_the_old_version_back()
    {
        var old = Snapshot(_it.Program);
        var full = new IOException("disk full");

        var error = SwapFails(_it.Applier(name =>
        {
            if (name == @"profiles\a.json")
            {
                throw full;
            }
        }));

        AssertRefused(error, UpdateStopReason.FileError, old);
        Assert.Same(full, error.InnerException);
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        Assert.False(Directory.Exists(_it.Paths.FailedFolder));
    }

    [Fact]
    public void Any_error_while_copying_brings_the_old_version_back()
    {
        var old = Snapshot(_it.Program);

        // At the last file, so that everything else is already copied, and with half of that file on the disk.
        var error = SwapFails(_it.Applier(name =>
        {
            if (name == Exe)
            {
                File.WriteAllText(NewProgram, "ne");
                throw new InvalidOperationException("unexpected");
            }
        }));

        AssertRefused(error, UpdateStopReason.FileError, old);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        Assert.False(Directory.Exists(_it.Paths.FailedFolder));
    }

    [Fact]
    public void The_program_file_gets_its_name_only_when_it_is_complete()
    {
        var attempts = 0;
        var wasLocked = false;
        FileStream? locked = null;
        try
        {
            _it.Applier(name =>
            {
                if (name == Exe)
                {
                    // The first attempt fails only if the copy goes to this place and not to the final name.
                    attempts++;
                    locked?.Dispose();
                    locked = attempts == 1 ? File.Open(NewProgram, FileMode.Create, FileAccess.Write, FileShare.None) : null;
                    wasLocked |= locked is not null;
                }
            }).Swap(_it.Staging);
        }
        finally
        {
            locked?.Dispose();
        }

        Assert.True(wasLocked);
        Assert.Equal(2, attempts);
        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));
        Assert.False(Directory.Exists(_it.Paths.FailedFolder));
    }

    [Fact]
    public void A_file_that_is_locked_for_a_moment_is_copied_in_a_later_attempt()
    {
        var attempts = 0;

        _it.Applier(name =>
        {
            if (name == @"locales\de.json" && ++attempts == 1)
            {
                // What a failed attempt can leave behind.
                File.WriteAllText(Path.Combine(_it.Program, name), "half a file that is longer than the real one");
                throw new IOException("locked");
            }
        }).Swap(_it.Staging);

        Assert.Equal(2, attempts);
        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));
    }

    [Fact]
    public void A_file_that_stays_locked_stops_the_swap_and_everything_is_as_before()
    {
        var old = Snapshot(_it.Program);
        var copied = new List<string>();
        UpdateApplyException error;
        using (LockFile(Path.Combine(_it.Program, "old-only.dll")))
        {
            error = SwapFails(_it.Applier(copied.Add));
        }

        AssertRefused(error, UpdateStopReason.FileError, old);
        Assert.IsAssignableFrom<IOException>(error.InnerException);
        Assert.Empty(copied);
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
    }

    [Fact]
    public void A_listed_entry_that_is_missing_in_the_staging_folder_stops_the_swap_before_any_change()
    {
        var old = Snapshot(_it.Program);
        var leftover = Write(_it.Paths.BackupFolder, "ancient.dll", "ancient");
        Directory.Delete(Path.Combine(_it.Staging, "locales"), recursive: true);

        AssertRefused(SwapFails(_it.Applier()), UpdateStopReason.FileError, old);

        // Noticed before the first change.
        Assert.True(File.Exists(leftover));
    }

    [Fact]
    public void A_rollback_after_a_complete_swap_brings_the_old_version_back()
    {
        var old = Snapshot(_it.Program);
        var applier = _it.Applier();
        applier.Swap(_it.Staging);

        applier.Rollback();

        Assert.Equal(old, Snapshot(_it.Program));
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        Assert.False(Directory.Exists(_it.Paths.FailedFolder));
    }

    [Fact]
    public async Task The_new_program_file_leaves_first_in_a_rollback()
    {
        var old = Snapshot(_it.Program);
        // It keeps trying to move the locked folder, long enough for a look at the program folder.
        var applier = new UpdateApplier(_it.Paths, _it.Log, attempts: int.MaxValue, retryDelay: TimeSpan.FromMilliseconds(1));
        applier.Swap(_it.Staging);
        File.WriteAllLines(Path.Combine(_it.Program, UpdateProduct.InstallListName), ["locales", "profiles", Exe]);
        Task rollback;
        using (LockFile(Path.Combine(_it.Program, "locales", "de.json")))
        {
            rollback = Task.Run(applier.Rollback);

            Assert.True(SpinWait.SpinUntil(() => !File.Exists(Path.Combine(_it.Program, Exe)), TimeSpan.FromSeconds(10)));
        }

        await rollback;
        Assert.Equal(old, Snapshot(_it.Program));
    }

    [Theory]
    [InlineData(Exe)]
    [InlineData(UpdateProduct.InstallListName)]
    [InlineData("old-only.dll")]
    [InlineData("profiles")]
    public void A_rollback_from_an_incomplete_backup_leaves_the_new_version_untouched(string missing)
    {
        var applier = _it.Applier();
        applier.Swap(_it.Staging);
        var path = Path.Combine(_it.Paths.BackupFolder, missing);
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
        else
        {
            File.Delete(path);
        }

        AssertRollbackChangesNothing(applier);
    }

    [Fact]
    public void A_rollback_from_a_backup_with_nothing_but_the_marker_leaves_the_new_version_untouched()
    {
        var applier = _it.Applier();
        applier.Swap(_it.Staging);
        Directory.Delete(_it.Paths.BackupFolder, recursive: true);
        Write(_it.Paths.BackupFolder, UpdatePaths.IncompleteMarkerName, "");

        AssertRollbackChangesNothing(applier);
        // The rollback did not write this marker, so it does not remove it either.
        Assert.True(File.Exists(_it.Marker));
    }

    [Fact]
    public void The_rest_of_an_incomplete_backup_does_not_block_later_updates()
    {
        var applier = _it.Applier();
        applier.Swap(_it.Staging);
        File.Delete(Path.Combine(_it.Paths.BackupFolder, Exe));

        AssertRollbackChangesNothing(applier);

        Assert.Equal(InstallProblem.None, UpdateInstallation.Check(_it.Paths, elevated: false));
        _it.CleanUp();
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        Assert.Equal("new", File.ReadAllText(Path.Combine(_it.Program, Exe)));
    }

    [Fact]
    public void An_entry_that_was_missing_before_the_swap_does_not_stop_the_rollback()
    {
        File.Delete(Path.Combine(_it.Program, "old-only.dll"));
        var old = Snapshot(_it.Program);
        var applier = _it.Applier();
        applier.Swap(_it.Staging);

        applier.Rollback();

        Assert.Equal(old, Snapshot(_it.Program));
    }

    [Fact]
    public void A_failed_swap_that_lost_a_part_of_the_backup_does_not_claim_to_be_rolled_back()
    {
        var error = SwapFails(_it.Applier(_ =>
        {
            File.Delete(Path.Combine(_it.Paths.BackupFolder, "old-only.dll"));
            throw new IOException("disk full");
        }));

        Assert.Equal(UpdateStopReason.FileError, error.Reason);
        Assert.False(error.RolledBack);
        // Everything that is still there came back.
        Assert.Equal("old", File.ReadAllText(Path.Combine(_it.Program, Exe)));
        Assert.Equal("old", File.ReadAllText(Path.Combine(_it.Program, @"profiles\a.json")));
    }

    [Fact]
    public async Task A_failed_swap_that_moved_nothing_is_rolled_back_even_without_the_backup_folder()
    {
        var old = Snapshot(_it.Program);
        using (LockFile(Path.Combine(_it.Program, Exe)))
        {
            var applier = new UpdateApplier(_it.Paths, _it.Log, attempts: 100, retryDelay: TimeSpan.FromMilliseconds(1));
            var swap = Task.Run(() => SwapFails(applier));
            Assert.True(SpinWait.SpinUntil(() => File.Exists(_it.Marker), TimeSpan.FromSeconds(10)));
            // The swap may still be writing the marker. A short pause, because it gives up soon and then removes the folder itself.
            FileRetry.Run(() => Directory.Delete(_it.Paths.BackupFolder, recursive: true), pause: TimeSpan.FromMilliseconds(1));

            Assert.True((await swap).RolledBack);
        }

        Assert.Equal(old, Snapshot(_it.Program));
    }

    [Theory]
    [InlineData(Exe, true)]
    [InlineData(Exe, false)]
    [InlineData(@"profiles\a.json", true)]
    [InlineData(@"profiles\a.json", false)]
    public void A_read_only_file_of_the_old_version_does_not_block_later_updates(string name, bool cleanUp)
    {
        SetReadOnly(Path.Combine(_it.Program, name));
        _it.Applier().Swap(_it.Staging);
        if (cleanUp)
        {
            _it.CleanUp(OldVersion);
            Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        }

        _it.Applier().Swap(_it.Staging);

        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));
        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Paths.BackupFolder));
    }

    [Fact]
    public void The_old_version_comes_back_while_the_new_one_still_runs()
    {
        var old = Snapshot(_it.Program);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), Path.Combine(_it.Staging, Exe), overwrite: true);
        var applier = _it.Applier();
        applier.Swap(_it.Staging);
        using var program = new RunningProgram(_it.Program);

        applier.Rollback();

        Assert.True(program.IsRunning);
        Assert.Equal(old, Snapshot(_it.Program));
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        // The running program keeps all its files, also those it has not opened yet.
        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Paths.FailedFolder));

        program.Dispose();
        // Windows may need a moment to let go of the exe; every round is one start of the app.
        for (var start = 0; start < 100 && Directory.Exists(_it.Paths.FailedFolder); start++)
        {
            _it.CleanUp(OldVersion);
            Thread.Sleep(10);
        }

        Assert.False(Directory.Exists(_it.Paths.FailedFolder));
        Assert.Equal(old, Snapshot(_it.Program));
    }

    [Fact]
    public void A_failed_version_that_still_runs_stops_the_next_swap_and_loses_nothing()
    {
        var old = Snapshot(_it.Program);
        using var program = new RunningProgram(_it.Paths.FailedFolder);
        var helper = Write(_it.Paths.FailedFolder, "helper.dll", "helper");

        AssertRefused(SwapFails(_it.Applier()), UpdateStopReason.FileError, old);

        Assert.True(File.Exists(helper));
        Assert.False(File.Exists(_it.Marker));
    }

    [Fact]
    public void Leftovers_of_an_earlier_update_are_replaced()
    {
        Write(_it.Paths.BackupFolder, "ancient.dll", "ancient");
        Write(_it.Paths.FailedFolder, "ancient.dll", "ancient");
        var old = Snapshot(_it.Program);
        var applier = _it.Applier();

        applier.Swap(_it.Staging);
        Assert.Equal(old, Snapshot(_it.Paths.BackupFolder));
        Assert.False(Directory.Exists(_it.Paths.FailedFolder));

        applier.Rollback();
        Assert.Equal(old, Snapshot(_it.Program));
    }

    [Fact]
    public void A_half_restored_backup_survives_cleanup_and_the_next_update()
    {
        // Windows lists it after the program, so only the order of the rollback keeps the program back.
        const string last = "zlib.dll";
        Write(_it.Program, last, "old");
        File.AppendAllText(Path.Combine(_it.Program, UpdateProduct.InstallListName), last);
        var applier = _it.Applier();
        applier.Swap(_it.Staging);
        var rest = Path.Combine(_it.Paths.BackupFolder, last);
        using (LockFile(rest))
        {
            Assert.ThrowsAny<IOException>(applier.Rollback);
        }

        Assert.True(File.Exists(rest));
        Assert.True(File.Exists(_it.Marker));
        // The program comes back last, so that a half restored folder cannot be started.
        Assert.False(File.Exists(Path.Combine(_it.Program, Exe)));

        _it.CleanUp(OldVersion);
        Assert.Equal(UpdateStopReason.IncompleteBackup, SwapFails(applier).Reason);
        Assert.Equal("old", File.ReadAllText(rest));
        Assert.Equal("old", File.ReadAllText(Path.Combine(_it.Paths.BackupFolder, Exe)));
        Assert.True(File.Exists(_it.Marker));
    }

    [Fact]
    public void A_backup_of_a_crashed_swap_survives_cleanup_and_the_next_update()
    {
        // The computer went off after the first move: the exe and nothing else is in the backup.
        Directory.CreateDirectory(_it.Paths.BackupFolder);
        File.WriteAllText(_it.Marker, "");
        File.Move(Path.Combine(_it.Program, Exe), Path.Combine(_it.Paths.BackupFolder, Exe));
        var rest = Snapshot(_it.Program);
        var backup = Snapshot(_it.Paths.BackupFolder);

        _it.CleanUp(OldVersion);
        AssertRefused(SwapFails(_it.Applier()), UpdateStopReason.IncompleteBackup, rest);

        Assert.Equal(backup, Snapshot(_it.Paths.BackupFolder));
        Assert.True(File.Exists(_it.Marker));
    }

    [Fact]
    public void A_backup_with_nothing_but_the_marker_does_not_stop_the_swap()
    {
        // The computer went off before the first move, or after everything had come back.
        Write(_it.Paths.BackupFolder, UpdatePaths.IncompleteMarkerName, "");
        var old = Snapshot(_it.Program);

        _it.Applier().Swap(_it.Staging);

        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));
        Assert.Equal(old, Snapshot(_it.Paths.BackupFolder));
        Assert.False(File.Exists(_it.Marker));
    }

    [Fact]
    public void A_swap_whose_rollback_fails_too_keeps_the_first_error_and_the_backup()
    {
        var full = new IOException("disk full");
        FileStream? locked = null;
        UpdateApplyException error;
        try
        {
            error = SwapFails(_it.Applier(_ =>
            {
                locked ??= LockFile(Path.Combine(_it.Paths.BackupFolder, "old-only.dll"));
                throw full;
            }));
        }
        finally
        {
            locked?.Dispose();
        }

        Assert.False(error.RolledBack);
        Assert.Equal(UpdateStopReason.FileError, error.Reason);
        Assert.Same(full, error.InnerException);
        Assert.Equal(2, _it.Log.Exceptions.Count);
        Assert.Same(full, _it.Log.Exceptions[0]);
        Assert.NotSame(full, _it.Log.Exceptions[1]);
        Assert.True(File.Exists(_it.Marker));
        Assert.True(File.Exists(Path.Combine(_it.Paths.BackupFolder, "old-only.dll")));
    }

    [Fact]
    public void A_backup_folder_that_cannot_be_removed_does_not_make_the_rollback_fail()
    {
        var old = Snapshot(_it.Program);
        var applier = _it.Applier();
        applier.Swap(_it.Staging);
        File.WriteAllText(_it.Marker, "");
        using (LockFile(_it.Marker))
        {
            applier.Rollback();
        }

        Assert.Equal(old, Snapshot(_it.Program));
        Assert.NotEmpty(_it.Log.Warnings);
    }

    [Fact]
    public void Files_of_the_user_always_stay()
    {
        var notes = Write(_it.Program, "my-notes.txt", "important");
        var applier = _it.Applier();

        applier.Swap(_it.Staging);
        Assert.Equal("important", File.ReadAllText(notes));
        applier.Rollback();
        Assert.Equal("important", File.ReadAllText(notes));
        applier.Swap(_it.Staging);
        _it.CleanUp();

        Assert.Equal("important", File.ReadAllText(notes));
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        Assert.Equal("new", File.ReadAllText(Path.Combine(_it.Program, Exe)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_a_list_nothing_is_touched(bool oldListIsMissing)
    {
        File.Delete(Path.Combine(oldListIsMissing ? _it.Program : _it.Staging, UpdateProduct.InstallListName));
        var old = Snapshot(_it.Program);

        AssertRefused(SwapFails(_it.Applier()), UpdateStopReason.NoInstallList, old);

        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
    }

    [Fact]
    public void A_file_of_the_user_with_the_name_of_a_new_entry_stops_the_swap_before_any_change()
    {
        Write(_it.Program, "LOCALES", "my file");
        var old = Snapshot(_it.Program);

        AssertRefused(SwapFails(_it.Applier()), UpdateStopReason.ForeignEntries, old);

        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
    }

    [Fact]
    public void Only_listed_entries_are_copied()
    {
        var notes = Write(_it.Program, "my-notes.txt", "important");
        Write(_it.Staging, "my-notes.txt", "not listed");

        _it.Applier().Swap(_it.Staging);

        Assert.Equal("important", File.ReadAllText(notes));
    }

    [Fact]
    public void A_rollback_without_a_backup_is_an_error_and_not_a_success()
    {
        var applier = _it.Applier();
        applier.Swap(_it.Staging);
        Directory.Delete(_it.Paths.BackupFolder, recursive: true);

        Assert.ThrowsAny<IOException>(applier.Rollback);

        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));
    }

    [Fact]
    public void A_rollback_without_the_list_of_the_new_version_moves_nothing_and_keeps_the_backup()
    {
        var old = Snapshot(_it.Program);
        var applier = _it.Applier();
        applier.Swap(_it.Staging);
        File.Delete(Path.Combine(_it.Program, UpdateProduct.InstallListName));
        var rest = Snapshot(_it.Program);

        Assert.ThrowsAny<IOException>(applier.Rollback);
        _it.CleanUp();

        Assert.Equal(rest, Snapshot(_it.Program));
        Assert.True(File.Exists(_it.Marker));
        File.Delete(_it.Marker);
        Assert.Equal(old, Snapshot(_it.Paths.BackupFolder));
    }

    /// <summary>Where the new program file waits for its final name.</summary>
    private string NewProgram => Path.Combine(_it.Paths.FailedFolder, Exe + ".new");

    private void AssertRollbackChangesNothing(UpdateApplier applier)
    {
        Assert.ThrowsAny<IOException>(applier.Rollback);

        Assert.Equal(Snapshot(_it.Staging), Snapshot(_it.Program));
        Assert.False(Directory.Exists(_it.Paths.FailedFolder));
    }

    private UpdateApplyException SwapFails(UpdateApplier applier) =>
        Assert.Throws<UpdateApplyException>(() => applier.Swap(_it.Staging));

    /// <summary>The program folder is as it was, whether nothing was changed or everything came back.</summary>
    private void AssertRefused(UpdateApplyException error, UpdateStopReason reason, SortedDictionary<string, string> before)
    {
        Assert.Equal(reason, error.Reason);
        Assert.True(error.RolledBack);
        Assert.Equal(before, Snapshot(_it.Program));
    }
}
