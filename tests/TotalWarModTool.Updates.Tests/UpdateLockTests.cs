namespace TotalWarModTool.Updates.Tests;

public class UpdateLockTests
{
    [Fact]
    public void The_lock_is_free_again_after_dispose()
    {
        using var temp = new TempDir();
        // Neither the root nor the folder of the installation exists yet.
        var paths = new UpdatePaths(temp.File("updates"), temp.File("app"));

        Assert.False(UpdateLock.IsHeld(paths));
        using (var held = UpdateLock.TryAcquire(paths))
        {
            Assert.NotNull(held);
            Assert.True(UpdateLock.IsHeld(paths));
            Assert.Null(UpdateLock.TryAcquire(paths));
        }

        Assert.False(UpdateLock.IsHeld(paths));
        Assert.False(File.Exists(paths.LockFile));
    }

    [Fact]
    public void A_folder_that_cannot_be_created_gives_no_lock()
    {
        using var temp = new TempDir();
        var paths = new UpdatePaths(temp.File("updates"), temp.File("app"));
        Directory.CreateDirectory(temp.File("updates"));
        File.WriteAllText(paths.OwnFolder, "in the way");

        Assert.Null(UpdateLock.TryAcquire(paths));
    }

    [Fact]
    public void Two_program_folders_can_update_at_the_same_time()
    {
        using var temp = new TempDir();
        var root = temp.File("updates");
        using var first = UpdateLock.TryAcquire(new UpdatePaths(root, temp.File("a")));
        using var second = UpdateLock.TryAcquire(new UpdatePaths(root, temp.File("b")));

        Assert.NotNull(first);
        Assert.NotNull(second);
    }
}
