using System.Diagnostics;
using TotalWarModTool.Launch;

namespace TotalWarModTool.App.Tests;

public class ProcessRunnerTests
{
    // where.exe: takes one name, ends within milliseconds, exits 0 on a hit and 1 without one.
    private static string Where => Path.Combine(Environment.SystemDirectory, "where.exe");

    [Fact] public void IsRunning_finds_the_own_process_and_not_a_made_up_name()
    {
        var runner = new ProcessRunner();
        Assert.True(runner.IsRunning(Process.GetCurrentProcess().ProcessName));
        Assert.False(runner.IsRunning("twmt_no_such_process_" + Guid.NewGuid().ToString("N")));
    }

    [Fact] public void StartDetached_reports_a_quick_non_zero_exit_with_its_code()
    {
        var result = new ProcessRunner().StartDetached(Where, "twmt_no_such_file_" + Guid.NewGuid().ToString("N"), Environment.SystemDirectory, TimeSpan.FromSeconds(5));
        Assert.Equal(new ProcessStart(false, 1, null), result);
    }

    [Fact] public void StartDetached_reports_a_quick_zero_exit_as_code_0() =>
        Assert.Equal(new ProcessStart(false, 0, null), new ProcessRunner().StartDetached(Where, "cmd.exe", Environment.SystemDirectory, TimeSpan.FromSeconds(5)));

    [Fact] public void StartDetached_with_a_zero_window_reports_started() =>
        Assert.True(new ProcessRunner().StartDetached(Where, "cmd.exe", Environment.SystemDirectory, TimeSpan.Zero).Started);

    [Fact] public void StartDetached_of_a_missing_executable_reports_the_error()
    {
        using var dir = new TempDir();
        var result = new ProcessRunner().StartDetached(dir.File("gone.exe"), "x", dir.Path, TimeSpan.FromSeconds(1));
        Assert.Equal((false, (int?)null, true), (result.Started, result.EarlyExitCode, result.Error is { Length: > 0 }));
    }
}
