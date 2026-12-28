using static TotalWarModTool.Updates.Tests.InstallationFixture;

namespace TotalWarModTool.Updates.Tests;

public sealed class UpdateInstallationTests : IDisposable
{
    private readonly InstallationFixture _it = new();

    public void Dispose() => _it.Dispose();

    [Theory]
    [InlineData(InstallProblem.None)]
    [InlineData(InstallProblem.NoInstallList)]
    [InlineData(InstallProblem.Elevated)]
    [InlineData(InstallProblem.IncompleteBackup)]
    [InlineData(InstallProblem.AlreadyRunning)]
    public void Check_names_the_problem(InstallProblem problem)
    {
        if (problem == InstallProblem.NoInstallList)
        {
            File.Delete(Path.Combine(_it.Program, UpdateProduct.InstallListName));
        }

        if (problem == InstallProblem.IncompleteBackup)
        {
            Write(_it.Paths.BackupFolder, UpdatePaths.IncompleteMarkerName, "");
            Write(_it.Paths.BackupFolder, Exe, "old");
        }

        using var held = problem == InstallProblem.AlreadyRunning ? UpdateLock.TryAcquire(_it.Paths) : null;

        Assert.Equal(problem, UpdateInstallation.Check(_it.Paths, elevated: problem == InstallProblem.Elevated));
    }

    [Fact]
    public void Several_problems_are_named_in_the_order_of_the_enum()
    {
        var list = Path.Combine(_it.Program, UpdateProduct.InstallListName);
        File.Delete(list);
        Write(_it.Paths.BackupFolder, UpdatePaths.IncompleteMarkerName, "");
        Write(_it.Paths.BackupFolder, Exe, "old");
        using var held = UpdateLock.TryAcquire(_it.Paths);

        Assert.Equal(InstallProblem.NoInstallList, UpdateInstallation.Check(_it.Paths, elevated: true));
        File.WriteAllText(list, Exe);
        Assert.Equal(InstallProblem.Elevated, UpdateInstallation.Check(_it.Paths, elevated: true));
        Assert.Equal(InstallProblem.IncompleteBackup, UpdateInstallation.Check(_it.Paths, elevated: false));
        File.Delete(_it.Marker);
        Assert.Equal(InstallProblem.AlreadyRunning, UpdateInstallation.Check(_it.Paths, elevated: false));
    }

    [Fact]
    public void A_backup_with_nothing_but_the_marker_is_no_problem()
    {
        Write(_it.Paths.BackupFolder, UpdatePaths.IncompleteMarkerName, "");

        Assert.Equal(InstallProblem.None, UpdateInstallation.Check(_it.Paths, elevated: false));
    }

    [Fact]
    public void An_update_folder_that_cannot_be_created_is_not_a_running_update()
    {
        Directory.Delete(_it.Paths.OwnFolder, recursive: true);
        File.WriteAllText(_it.Paths.OwnFolder, "in the way");

        Assert.Equal(InstallProblem.None, UpdateInstallation.Check(_it.Paths, elevated: false));
    }

    [Fact]
    public void CanWrite_tells_a_writable_folder_and_leaves_nothing_behind()
    {
        var folder = Path.Combine(_it.UpdateRoot, "empty");
        Assert.False(UpdateInstallation.CanWrite(folder));

        Directory.CreateDirectory(folder);
        Assert.True(UpdateInstallation.CanWrite(folder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }
}
