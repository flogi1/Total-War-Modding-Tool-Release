using System.Diagnostics;
using static TotalWarModTool.Updates.Tests.InstallationFixture;

namespace TotalWarModTool.Updates.Tests;

public sealed class RetiredFolderTests : IDisposable
{
    private readonly InstallationFixture _it = new();

    public void Dispose() => _it.Dispose();

    private string Folder => _it.Paths.FailedFolder;

    [Fact]
    public void Read_only_files_and_folders_are_removed()
    {
        SetReadOnly(Write(Folder, Exe, "x"));
        SetReadOnly(Write(Folder, @"sub\deep\a.dll", "x"));
        SetReadOnly(Path.Combine(Folder, "sub"));

        Assert.True(TryDelete());

        Assert.False(Directory.Exists(Folder));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_folder_with_a_running_program_stays_exactly_as_it_was(bool readOnly)
    {
        using var program = new RunningProgram(Folder);
        var exe = Path.Combine(Folder, Exe);
        var helper = Write(Folder, @"sub\helper.dll", "helper");
        if (readOnly)
        {
            SetReadOnly(exe);
        }

        SetReadOnly(helper);
        var before = (File.GetAttributes(exe), File.GetAttributes(helper));

        Assert.False(TryDelete());

        Assert.True(program.IsRunning);
        Assert.Equal(before, (File.GetAttributes(exe), File.GetAttributes(helper)));
    }

    [Fact]
    public void A_link_is_removed_without_touching_what_it_points_to()
    {
        var elsewhere = Path.Combine(_it.UpdateRoot, "elsewhere");
        var foreign = Write(elsewhere, "foreign.txt", "important");
        SetReadOnly(foreign);
        Directory.CreateDirectory(Folder);
        // A junction, because a symbolic link needs special rights.
        using (var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(Folder, "link")}\" \"{elsewhere}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!)
        {
            link.WaitForExit();
            Assert.Equal(0, link.ExitCode);
        }

        Assert.True(TryDelete());

        Assert.False(Directory.Exists(Folder));
        Assert.Equal("important", File.ReadAllText(foreign));
        Assert.True(File.GetAttributes(foreign).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void No_error_of_any_kind_gets_out()
    {
        using var locked = LockFile(Write(Folder, "locked.dll", "x"));

        // The pause is invalid, so that the second attempt ends in an error that is none of the file system.
        Assert.False(RetiredFolder.TryDelete(Folder, _it.Log, attempts: 2, TimeSpan.FromMilliseconds(-2)));

        Assert.IsType<ArgumentOutOfRangeException>(Assert.Single(_it.Log.Exceptions));
    }

    private bool TryDelete() => RetiredFolder.TryDelete(Folder, _it.Log, attempts: 3, TimeSpan.FromMilliseconds(1));
}
