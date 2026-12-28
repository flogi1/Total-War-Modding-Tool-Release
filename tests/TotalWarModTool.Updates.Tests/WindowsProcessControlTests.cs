using System.ComponentModel;
using System.Diagnostics;

namespace TotalWarModTool.Updates.Tests;

public sealed class WindowsProcessControlTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly WindowsProcessControl _processes = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(@"C:\TWMT\TotalWarModTool.exe", @"C:\TWMT", true)]
    [InlineData(@"C:\TWMT\TotalWarModTool.exe", @"C:\TWMT\", true)]
    [InlineData(@"c:\twmt\TotalWarModTool.exe", @"C:\TWMT", true)]
    [InlineData(@"C:\TWMT2\TotalWarModTool.exe", @"C:\TWMT", false)]
    [InlineData(@"C:\TWMT\sub\TotalWarModTool.exe", @"C:\TWMT", false)]
    [InlineData(@"D:\TotalWarModTool.exe", @"D:\", true)]
    [InlineData(@"D:\dev\TotalWarModTool.exe", @"D:\", false)]
    // The path cannot be read: better one window too many than a swap under a running program.
    [InlineData(null, @"C:\TWMT", true)]
    public void A_program_belongs_to_the_folder_it_lies_in(string? exe, string folder, bool expected) =>
        Assert.Equal(expected, WindowsProcessControl.MayRunFrom(exe, folder));

    [Theory]
    [InlineData(@"C:\TWMT\TotalWarModTool.exe", false, true)]
    [InlineData(@"C:\TWMT\TotalWarModTool.exe", true, false)]
    [InlineData(@"C:\other\TotalWarModTool.exe", false, false)]
    // The path cannot be read, for example because the process is just ending.
    [InlineData(null, false, true)]
    [InlineData(null, true, false)]
    public void A_process_that_has_ended_does_not_count_even_if_Windows_still_lists_it(string? exe, bool ended, bool expected) =>
        Assert.Equal(expected, WindowsProcessControl.IsOpenIn(exe, @"C:\TWMT", () => ended));

    [Fact]
    public void A_process_that_Windows_tells_nothing_about_counts() =>
        Assert.True(WindowsProcessControl.IsOpenIn(null, @"C:\TWMT", () => throw new Win32Exception(5)));

    [Fact]
    public void A_running_program_is_found_and_ended()
    {
        var folder = _temp.File("Program Ä");
        using var program = new RunningProgram(folder);

        // Only this process counts: the real app may run on this computer.
        Assert.Contains(program.Id, _processes.FindInFolder(folder, Environment.ProcessId));
        Assert.Contains(program.Id, _processes.FindInFolder(folder.Replace('\\', '/') + "/", Environment.ProcessId));
        Assert.DoesNotContain(program.Id, _processes.FindInFolder(_temp.File("other"), Environment.ProcessId));
        Assert.DoesNotContain(program.Id, _processes.FindInFolder(folder, program.Id));
        Assert.False(_processes.HasExited(program.Id));

        _processes.Kill(program.Id);

        AssertExits(program.Id);
        Assert.DoesNotContain(program.Id, _processes.FindInFolder(folder, Environment.ProcessId));

        // It has ended already: nothing to do.
        _processes.Kill(program.Id);
    }

    [Fact]
    public void A_started_program_gets_its_arguments()
    {
        var folder = Directory.CreateDirectory(_temp.File("Program Ä")).FullName;
        var exe = Path.Combine(folder, UpdateProduct.ExecutableName);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), exe);

        var created = Path.Combine(folder, "a b");
        var pid = _processes.Start(exe, ["/c", "mkdir", created]);

        AssertExits(pid);
        Assert.True(Directory.Exists(created));

        // A rollback deletes the program that has failed.
        FileRetry.Run(() => File.Delete(exe));
        Assert.False(File.Exists(exe));
    }

    // A new attempt moves the staging folder away while an old updater may still show a message from it.
    [Fact]
    public void The_folder_of_a_started_program_can_be_renamed()
    {
        var folder = Directory.CreateDirectory(_temp.File("staging")).FullName;
        var exe = Path.Combine(folder, UpdateProduct.ExecutableName);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);

        var pid = _processes.Start(exe, ["-n", "60", "127.0.0.1"]);
        try
        {
            // Only a program that is really up holds its working directory.
            Assert.True(SpinWait.SpinUntil(() => FindIn(folder) == pid, TimeSpan.FromSeconds(10)));

            Directory.Move(folder, _temp.File("staging.old"));

            Assert.False(_processes.HasExited(pid));
        }
        finally
        {
            _processes.Kill(pid);
            AssertExits(pid);
        }
    }

    [Fact]
    public void A_program_that_was_opened_from_the_ended_one_keeps_running()
    {
        var folder = Directory.CreateDirectory(_temp.File("app")).FullName;
        var exe = Path.Combine(folder, UpdateProduct.ExecutableName);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), exe);
        var childFolder = Directory.CreateDirectory(Path.Combine(folder, "child")).FullName;
        var childExe = Path.Combine(childFolder, UpdateProduct.ExecutableName);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), childExe);

        // With "call" in front, cmd leaves the quotes of a path with spaces alone.
        var pid = _processes.Start(exe, ["/c", "call", childExe, "-n", "60", "127.0.0.1", ">nul"]);
        int? child = null;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => (child = FindIn(childFolder)) is not null, TimeSpan.FromSeconds(10)));

            _processes.Kill(pid);

            AssertExits(pid);
            Assert.False(_processes.HasExited(child!.Value));
        }
        finally
        {
            _processes.Kill(pid);
            if (child is { } id)
            {
                _processes.Kill(id);
                AssertExits(id);
            }
        }
    }

    [Fact]
    public void A_missing_program_cannot_be_started() =>
        Assert.Throws<Win32Exception>(() => _processes.Start(_temp.File(UpdateProduct.ExecutableName), []));

    /// <summary>
    /// Only a process whose path is known. One that cannot be read counts for every folder in <see cref="WindowsProcessControl"/>, and here it
    /// would be the real app or a program of another test that is just starting or ending.
    /// </summary>
    private static int? FindIn(string folder)
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(UpdateProduct.ExecutableName)))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { } file && WindowsProcessControl.MayRunFrom(file, folder))
                    {
                        return process.Id;
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // Its path cannot be read.
                }
            }
        }

        return null;
    }

    private void AssertExits(int pid) => Assert.True(SpinWait.SpinUntil(() => _processes.HasExited(pid), TimeSpan.FromSeconds(10)));
}
