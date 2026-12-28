using System.Diagnostics;
using static TotalWarModTool.Updates.Tests.InstallationFixture;

namespace TotalWarModTool.Updates.Tests;

public sealed class UpdateAttemptTests : IDisposable
{
    private readonly InstallationFixture _it = new();
    private readonly FakeProcessControl _processes = new();

    public void Dispose() => _it.Dispose();

    [Fact]
    public void An_attempt_is_found_until_it_is_removed()
    {
        Assert.Null(Find());

        UpdateAttempt.Write(_it.Paths, NewVersion);

        Assert.Equal(NewVersion, Find());
        Assert.Equal(NewVersion, Find());
        AssertLockIsFree();

        UpdateAttempt.Remove(_it.Paths, NewVersion, _it.Log);

        Assert.Null(Find());
        Assert.False(File.Exists(_it.Paths.AttemptFile(NewVersion)));
        AssertNothingLogged();
    }

    [Fact]
    public void Only_newer_versions_count()
    {
        UpdateAttempt.Write(_it.Paths, new AppVersion(1, 0, 0));
        UpdateAttempt.Write(_it.Paths, OldVersion);

        Assert.Null(Find());

        UpdateAttempt.Write(_it.Paths, new AppVersion(1, 3, 0));
        UpdateAttempt.Write(_it.Paths, NewVersion);

        Assert.Equal(new AppVersion(1, 3, 0), Find());
        Assert.Equal([_it.Paths.StagingFolder(new AppVersion(1, 3, 0))], _processes.SearchedFolders);
        AssertNothingLogged();
    }

    [Fact]
    public void While_the_lock_is_held_nothing_is_reported()
    {
        UpdateAttempt.Write(_it.Paths, NewVersion);

        using (UpdateLock.TryAcquire(_it.Paths))
        {
            Assert.Null(Find());
        }

        AssertNothingLogged();
        AssertHeldBack("lock");
        Assert.Equal(NewVersion, Find());
        Assert.Single(_it.Log.Infos);
    }

    [Fact]
    public void While_an_updater_runs_from_the_staging_folder_nothing_is_reported()
    {
        UpdateAttempt.Write(_it.Paths, NewVersion);
        _processes.InFolder.Add(42);

        Assert.Null(Find());
        Assert.Equal([_it.Staging], _processes.SearchedFolders);
        AssertLockIsFree();
        AssertNothingLogged();
        AssertHeldBack("staging folder");

        _processes.InFolder.Clear();
        Assert.Equal(NewVersion, Find());
        Assert.Single(_it.Log.Infos);
    }

    [Fact]
    public void Removing_works_while_the_updater_holds_the_lock()
    {
        UpdateAttempt.Write(_it.Paths, NewVersion);

        using (UpdateLock.TryAcquire(_it.Paths))
        {
            UpdateAttempt.Remove(_it.Paths, NewVersion, _it.Log);
        }

        Assert.False(File.Exists(_it.Paths.AttemptFile(NewVersion)));
        AssertNothingLogged();
    }

    [Fact]
    public void Without_an_update_folder_nothing_is_created()
    {
        var paths = new UpdatePaths(_it.UpdateRoot + " none", _it.Program);

        Assert.Null(UpdateAttempt.FindUnfinished(paths, OldVersion, _processes, _it.Log));
        UpdateAttempt.Remove(paths, NewVersion, _it.Log);

        Assert.False(Directory.Exists(_it.UpdateRoot + " none"));
        AssertNothingLogged();
    }

    [Fact]
    public void A_failing_search_for_processes_reports_nothing()
    {
        UpdateAttempt.Write(_it.Paths, NewVersion);
        _processes.OnFind = () => throw new InvalidOperationException("no list");

        Assert.Null(Find());

        Assert.Single(_it.Log.Errors);
        Assert.Empty(_it.Log.Warnings);
        Assert.Empty(_it.Log.Infos);
        AssertLockIsFree();
    }

    [Fact]
    public void A_file_that_cannot_be_removed_is_tried_again_and_then_only_logged()
    {
        UpdateAttempt.Write(_it.Paths, NewVersion);

        var time = Stopwatch.StartNew();
        using (LockFile(_it.Paths.AttemptFile(NewVersion)))
        {
            UpdateAttempt.Remove(_it.Paths, NewVersion, _it.Log);
        }

        // Two pauses of 50 ms. Only the lower limit, a little below: the computer may be busy, and Windows may wake a thread early.
        Assert.True(time.ElapsedMilliseconds >= 80, $"{time.ElapsedMilliseconds} ms");
        Assert.Single(_it.Log.Warnings);
        Assert.Empty(_it.Log.Errors);
    }

    [Fact]
    public void The_cleanup_keeps_an_attempt_of_a_newer_version()
    {
        var newer = new AppVersion(1, 3, 0);
        UpdateAttempt.Write(_it.Paths, newer);

        _it.CleanUp(NewVersion);

        Assert.True(File.Exists(_it.Paths.AttemptFile(newer)));
    }

    private AppVersion? Find() => UpdateAttempt.FindUnfinished(_it.Paths, OldVersion, _processes, _it.Log);

    private void AssertLockIsFree() => Assert.False(UpdateLock.IsHeld(_it.Paths));

    private void AssertHeldBack(string condition)
    {
        var line = Assert.Single(_it.Log.Infos);
        Assert.Contains(NewVersion.ToString(), line);
        Assert.Contains(condition, line);
    }

    private void AssertNothingLogged()
    {
        Assert.Empty(_it.Log.Errors);
        Assert.Empty(_it.Log.Warnings);
    }
}
