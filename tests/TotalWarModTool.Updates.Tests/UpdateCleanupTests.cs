using static TotalWarModTool.Updates.Tests.InstallationFixture;

namespace TotalWarModTool.Updates.Tests;

public sealed class UpdateCleanupTests : IDisposable
{
    private readonly InstallationFixture _it = new();

    public void Dispose() => _it.Dispose();

    [Fact]
    public void Cleanup_removes_backup_failed_version_and_old_version_folders()
    {
        var before = Snapshot(_it.Program);
        Write(_it.Paths.BackupFolder, Exe, "x");
        Write(_it.Paths.FailedFolder, Exe, "x");
        foreach (var name in new[] { "1.0.0", "1.1.0", "1.2.0", "1.3.0", "other" })
        {
            Write(_it.Paths.OwnFolder, name + @"\staging\a.txt", "a");
            Write(_it.Paths.OwnFolder, name + @"\download\a.zip", "a");
        }

        _it.CleanUp(new AppVersion(1, 2, 0));

        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
        Assert.False(Directory.Exists(_it.Paths.FailedFolder));
        Assert.Equal(["1.3.0", "other"], Names(_it.Paths.OwnFolder));
        Assert.Equal(before, Snapshot(_it.Program));
    }

    [Fact]
    public void Cleanup_removes_a_backup_with_nothing_but_the_marker()
    {
        Write(_it.Paths.BackupFolder, UpdatePaths.IncompleteMarkerName, "");

        _it.CleanUp();

        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
    }

    [Fact]
    public void Cleanup_does_nothing_while_an_update_runs()
    {
        var backup = Write(_it.Paths.BackupFolder, Exe, "x");
        var failed = Write(_it.Paths.FailedFolder, Exe, "x");

        using (UpdateLock.TryAcquire(_it.Paths))
        {
            _it.CleanUp();
        }

        Assert.True(File.Exists(backup));
        Assert.True(File.Exists(failed));
        Assert.True(Directory.Exists(_it.Staging));
    }

    [Fact]
    public void Cleanup_leaves_the_folders_of_another_installation_alone()
    {
        var other = new UpdatePaths(_it.UpdateRoot, _it.Program + " 2");
        var files = new[]
        {
            Write(other.StagingFolder(OldVersion), Exe, "x"),
            Write(other.BackupFolder, Exe, "x"),
            Write(other.FailedFolder, Exe, "x"),
        };

        _it.CleanUp();

        Assert.All(files, file => Assert.True(File.Exists(file)));
        Assert.False(Directory.Exists(_it.Staging));
    }

    [Fact]
    public void What_cannot_be_deleted_stays_for_the_next_start()
    {
        var locked = Write(_it.Paths.BackupFolder, "locked.dll", "x");
        Write(_it.Paths.FailedFolder, Exe, "x");
        using (LockFile(locked))
        {
            _it.CleanUp();

            Assert.True(File.Exists(locked));
            Assert.False(Directory.Exists(_it.Paths.FailedFolder));
            Assert.False(Directory.Exists(_it.Staging));
        }

        _it.CleanUp();
        Assert.False(Directory.Exists(_it.Paths.BackupFolder));
    }

    [Theory]
    [InlineData("staging")]
    [InlineData("staging.old")]
    public void A_program_that_runs_from_a_version_folder_keeps_its_files(string folder)
    {
        folder = Path.Combine(_it.Paths.VersionFolder(OldVersion), folder);
        using var program = new RunningProgram(folder);
        var helper = Write(folder, "helper.dll", "helper");

        _it.CleanUp();

        Assert.True(program.IsRunning);
        Assert.True(File.Exists(helper));
    }

    private static IEnumerable<string?> Names(string folder) =>
        Directory.GetDirectories(folder).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal);
}
