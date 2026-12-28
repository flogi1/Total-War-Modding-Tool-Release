using System.Diagnostics;
using Xunit.Abstractions;

namespace TotalWarModTool.Projects.Tests;

public class ChainFilesTests(ITestOutputHelper output)
{
    private static readonly DateTime T1000 = new(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);

    private static string Project(TempDir dir)
    {
        Directory.CreateDirectory(Path.Combine(dir.Path, "pack"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "build"));
        return dir.Path;
    }

    private static string Touch(string path, DateTime utc, byte[]? bytes = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes ?? [1]);
        File.SetLastWriteTimeUtc(path, utc);
        return path;
    }

    // Folder write times count too, and creating a file or a link moves the time of its folder: called last, it sets the pack folder and every
    // folder below it (links skipped) to utc.
    private static void SettleFolders(string project, DateTime utc)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(Path.Combine(project, "pack")));
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            folder.LastWriteTimeUtc = utc;
            foreach (var sub in folder.EnumerateDirectories().Where(sub => !sub.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            {
                pending.Push(sub);
            }
        }
    }

    [Fact] public void A_project_without_a_pack_folder_reads_as_ok_with_no_built_pack()
    {
        using var dir = new TempDir();

        var files = ChainFiles.Read(dir.Path, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

        Assert.Equal(FolderRead.Ok, files.PackFolder);
        Assert.Equal(FolderRead.Ok, files.BuildFolder);
        Assert.Null(files.BuiltPack);
        Assert.Null(files.NewerSource);
        Assert.Null(files.DataFile);
    }

    [Fact] public void The_built_pack_and_the_newest_source_file_in_a_subfolder_are_found()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "build", "my.pack"), T1000, [1, 2, 3]);
        Touch(Path.Combine(project, "pack", "script", "old.lua"), T1000.AddMinutes(-5));
        Touch(Path.Combine(project, "pack", "db", "x", "a.tsv"), T1000.AddMinutes(5));
        SettleFolders(project, T1000.AddMinutes(-10));

        var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

        Assert.Equal(new InstalledPack("my.pack", 3, T1000), files.BuiltPack);
        Assert.Equal(new NewerSource(@"db\x\a.tsv", T1000.AddMinutes(5)), files.NewerSource);
        Assert.Equal(FolderRead.Ok, files.PackFolder);
        Assert.Equal(FolderRead.Ok, files.BuildFolder);
    }

    [Fact] public void A_source_with_the_same_write_time_as_the_pack_is_not_newer()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "build", "my.pack"), T1000);
        Touch(Path.Combine(project, "pack", "a.lua"), T1000);
        SettleFolders(project, T1000);

        var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

        Assert.NotNull(files.BuiltPack);
        Assert.Null(files.NewerSource);
    }

    [Fact] public void A_newer_source_without_a_built_pack_is_not_reported()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "pack", "a.lua"), T1000);

        var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

        Assert.Null(files.BuiltPack);
        Assert.Null(files.NewerSource);
    }

    [Fact] public void Ignored_editor_files_and_links_do_not_count()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "build", "my.pack"), T1000);
        Touch(Path.Combine(project, "pack", "a.tsv"), T1000.AddMinutes(-1));
        Touch(Path.Combine(project, "pack", "~$a.tsv"), T1000.AddHours(1));
        var outside = Path.Combine(dir.Path, "outside");
        Touch(Path.Combine(outside, "secret.bin"), T1000.AddHours(2));
        var link = Path.Combine(project, "pack", "linked");
        if (!JunctionHelper.TryCreate(link, outside))
        {
            return;   // junctions cannot be created in this environment
        }

        try
        {
            SettleFolders(project, T1000.AddMinutes(-1));
            var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

            Assert.Equal(FolderRead.Ok, files.PackFolder);
            Assert.Null(files.NewerSource);
        }
        finally
        {
            Directory.Delete(link);   // the link itself, never the target behind it
        }
    }

    [Fact] public void A_linked_pack_folder_is_unreadable_and_a_linked_build_folder_too()
    {
        using var dir = new TempDir();
        var outside = Path.Combine(dir.Path, "outside");
        Directory.CreateDirectory(outside);
        var project = Path.Combine(dir.Path, "project");
        Directory.CreateDirectory(project);
        var packLink = Path.Combine(project, "pack");
        var buildLink = Path.Combine(project, "build");
        if (!JunctionHelper.TryCreate(packLink, outside))
        {
            return;   // junctions cannot be created in this environment
        }

        try
        {
            if (!JunctionHelper.TryCreate(buildLink, outside))
            {
                return;
            }

            try
            {
                var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

                Assert.Equal(new FolderRead(FolderReadStatus.Unreadable, "the pack folder is a link"), files.PackFolder);
                Assert.Equal(FolderReadStatus.Unreadable, files.BuildFolder.Status);
                Assert.Contains("link", files.BuildFolder.Detail);
                Assert.Null(files.BuiltPack);
                Assert.Null(files.NewerSource);
            }
            finally
            {
                Directory.Delete(buildLink);
            }
        }
        finally
        {
            Directory.Delete(packLink);
        }
    }

    [Fact] public void A_file_where_the_pack_folder_should_be_is_unreadable_with_the_error_text()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "pack"), "x");

        var files = ChainFiles.Read(dir.Path, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

        Assert.Equal(FolderReadStatus.Unreadable, files.PackFolder.Status);
        Assert.False(string.IsNullOrEmpty(files.PackFolder.Detail));
        Assert.Equal(FolderRead.Ok, files.BuildFolder);
    }

    [Fact] public void Deleting_a_source_file_after_the_build_makes_the_build_older()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "build", "my.pack"), T1000);
        Touch(Path.Combine(project, "pack", "db", "x", "a.tsv"), T1000.AddMinutes(-5));
        var deleted = Touch(Path.Combine(project, "pack", "db", "x", "b.tsv"), T1000.AddMinutes(-5));
        SettleFolders(project, T1000.AddMinutes(-5));
        Assert.Null(ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None).NewerSource);

        // A delete (like a rename or a restore from the trash) leaves the times of the remaining files alone; only its folder's time moves.
        File.Delete(deleted);
        var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

        Assert.Equal(@"db\x\", files.NewerSource?.RelativeFile);
        Assert.True(files.NewerSource!.LastWriteTimeUtc > T1000);
        var build = BuildChain.Compute(new BuildChainInput(Guid.NewGuid(), [], "my.pack", null, null, files))[ChainStep.Build];
        Assert.Equal((ChainStatus.Stale, ChainReason.SourceNewer, @"db\x\"), (build.Status, build.Reason, build.File));
    }

    [Fact] public void Deleting_a_source_file_directly_in_the_pack_folder_names_the_pack_folder()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "build", "my.pack"), T1000);
        Touch(Path.Combine(project, "pack", "db", "x", "a.tsv"), T1000.AddMinutes(-5));
        var deleted = Touch(Path.Combine(project, "pack", "b.lua"), T1000.AddMinutes(-5));
        SettleFolders(project, T1000.AddMinutes(-5));

        File.Delete(deleted);
        var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

        Assert.Equal(@"pack\", files.NewerSource?.RelativeFile);
        Assert.True(files.NewerSource!.LastWriteTimeUtc > T1000);
    }

    [Fact] public void A_saved_file_is_named_although_its_folder_is_a_little_newer()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "build", "my.pack"), T1000);
        Touch(Path.Combine(project, "pack", "db", "x", "a.tsv"), T1000.AddMinutes(1));
        SettleFolders(project, T1000.AddMinutes(-5));

        // A save through a temp file and a rename: the folder's time is a few milliseconds after the file's.
        Directory.SetLastWriteTimeUtc(Path.Combine(project, "pack", "db", "x"), T1000.AddMinutes(1).AddMilliseconds(4));
        Directory.SetLastWriteTimeUtc(Path.Combine(project, "pack"), T1000.AddMinutes(1).AddMilliseconds(5));

        var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);

        Assert.Equal(new NewerSource(@"db\x\a.tsv", T1000.AddMinutes(1)), files.NewerSource);
    }

    [Fact] public void The_write_time_of_a_folder_alone_counts_and_the_pack_folder_is_named_pack()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "build", "my.pack"), T1000);
        Touch(Path.Combine(project, "pack", "db", "x", "a.tsv"), T1000.AddMinutes(-5));
        SettleFolders(project, T1000.AddMinutes(-5));

        NewerSource? Newest() => ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None).NewerSource;

        Directory.SetLastWriteTimeUtc(Path.Combine(project, "pack", "db", "x"), T1000.AddMinutes(1));
        Assert.Equal(new NewerSource(@"db\x\", T1000.AddMinutes(1)), Newest());

        Directory.SetLastWriteTimeUtc(Path.Combine(project, "pack"), T1000.AddMinutes(2));
        Assert.Equal(new NewerSource(@"pack\", T1000.AddMinutes(2)), Newest());
    }

    [Fact] public void The_data_file_is_read_under_the_installed_name_when_the_data_folder_is_given()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        var data = Path.Combine(dir.Path, "data");
        Touch(Path.Combine(data, "my.pack"), T1000, [1, 2, 3, 4]);
        Touch(Path.Combine(data, "old.pack"), T1000.AddMinutes(-1), [1, 2]);

        InstalledPack? DataFile(string packName, string? installed, string? dataFolder) =>
            ChainFiles.Read(project, packName, installedFileName: installed, dataFolder: dataFolder, CancellationToken.None).DataFile;

        Assert.Null(DataFile("my.pack", "my.pack", null));
        Assert.Null(DataFile("my.pack", null, data));                                   // never installed: nothing to look at
        Assert.Null(DataFile("my.pack", "other.pack", data));
        Assert.Equal(new InstalledPack("my.pack", 4, T1000), DataFile("my.pack", "my.pack", data));

        // After a rename of the pack the data folder still holds the pack under the name it was installed with.
        Assert.Equal(new InstalledPack("old.pack", 2, T1000.AddMinutes(-1)), DataFile("my.pack", "old.pack", data));
    }

    [Fact] public void A_cancelled_token_throws_before_anything_is_read()
    {
        using var dir = new TempDir();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => ChainFiles.Read(Project(dir), "my.pack", installedFileName: null, dataFolder: null, cts.Token));
    }

    [Fact] public void Timed_out_marks_both_folders_and_nothing_else()
    {
        var files = ChainFiles.TimedOut("took too long");

        Assert.Equal(new FolderRead(FolderReadStatus.TimedOut, "took too long"), files.PackFolder);
        Assert.Equal(new FolderRead(FolderReadStatus.TimedOut, "took too long"), files.BuildFolder);
        Assert.Null(files.BuiltPack);
        Assert.Null(files.NewerSource);
        Assert.Null(files.DataFile);
    }

    [Fact] public void Reading_a_thousand_files_stays_far_below_the_two_second_limit()
    {
        using var dir = new TempDir();
        var project = Project(dir);
        Touch(Path.Combine(project, "build", "my.pack"), T1000);
        for (var folder = 0; folder < 20; folder++)
        {
            for (var file = 0; file < 50; file++)
            {
                Touch(Path.Combine(project, "pack", "db", $"f{folder}", $"file{file}.tsv"), T1000.AddSeconds(-1));
            }
        }

        SettleFolders(project, T1000.AddSeconds(-1));

        var stopwatch = Stopwatch.StartNew();
        var files = ChainFiles.Read(project, "my.pack", installedFileName: null, dataFolder: null, CancellationToken.None);
        stopwatch.Stop();

        output.WriteLine($"Read of 1000 files took {stopwatch.ElapsedMilliseconds} ms");
        Assert.Equal(FolderRead.Ok, files.PackFolder);
        Assert.Null(files.NewerSource);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"took {stopwatch.ElapsedMilliseconds} ms");
    }
}
