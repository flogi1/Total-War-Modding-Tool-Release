namespace TotalWarModTool.Updates.Tests;

public class UpdatePathsTests
{
    [Theory]
    [InlineData(@"C:\App")]
    [InlineData(@"c:\app\")]
    [InlineData(@"C:\x\..\App")]
    public void The_same_program_folder_has_one_place(string folder)
    {
        var expected = new UpdatePaths(@"C:\u", @"C:\App").OwnFolder;

        Assert.Equal(expected, new UpdatePaths(@"C:\u", folder).OwnFolder);
        Assert.NotEqual(expected, new UpdatePaths(@"C:\u", @"C:\App2").OwnFolder);
    }

    // Contract between the versions: the old application asks for this lock, the new updater holds it.
    // The names were computed with Python: hashlib.sha256(folder.upper().encode("utf-8")).hexdigest()[:16].
    [Theory]
    [InlineData(@"C:\App", @"C:\u\d0556e94376f4854\update.lock")]
    [InlineData(@"C:\Users\Jörg\Tools Ä", @"C:\u\4b991c7a6138cd27\update.lock")]
    public void The_place_of_the_lock_never_changes(string folder, string expected) =>
        Assert.Equal(expected, new UpdatePaths(@"C:\u", folder).LockFile);

    [Theory]
    [InlineData(@"C:\App\", @"C:\App")]
    [InlineData(@"D:\", @"D:\")]
    public void The_install_folder_loses_the_trailing_separator(string given, string expected) =>
        Assert.Equal(expected, new UpdatePaths(@"C:\u", given).InstallFolder);

    [Fact]
    public void The_attempt_file_lies_in_the_folder_of_the_new_version() =>
        Assert.Equal(@"C:\u\d0556e94376f4854\1.2.0\attempt.marker", new UpdatePaths(@"C:\u", @"C:\App").AttemptFile(new AppVersion(1, 2, 0)));

    [Fact]
    public void Everything_lies_below_the_own_folder_or_the_program_folder()
    {
        var paths = new UpdatePaths(@"C:\u", @"C:\App");
        var version = new AppVersion(1, 2, 0);
        const string own = @"C:\u\d0556e94376f4854";

        Assert.Equal(own, paths.OwnFolder);
        Assert.Equal(own + @"\1.2.0", paths.VersionFolder(version));
        Assert.Equal(own + @"\1.2.0\download", paths.DownloadFolder(version));
        Assert.Equal(own + @"\1.2.0\staging", paths.StagingFolder(version));
        Assert.Equal(own + @"\1.2.0\started.marker", paths.StartMarker(version));
        Assert.Equal(@"C:\App\.update-backup", paths.BackupFolder);
        Assert.Equal(@"C:\App\.update-failed", paths.FailedFolder);
    }
}
