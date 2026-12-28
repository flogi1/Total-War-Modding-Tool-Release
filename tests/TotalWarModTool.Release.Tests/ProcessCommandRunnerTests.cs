using System.Diagnostics;

namespace TotalWarModTool.Release.Tests;

public class ProcessCommandRunnerTests
{
    [Fact]
    public async Task Output_and_exit_code_are_captured()
    {
        var log = new List<string>();

        var result = await Run("echo one& echo two& exit /b 3", log: log.Add);

        Assert.Equal(3, result.ExitCode);
        Assert.Equal(new[] { "one", "two" }, result.Output);
        Assert.Contains("one", log);
        Assert.Contains("two", log);
    }

    [Fact]
    public async Task The_environment_is_passed_on()
    {
        var result = await Run("echo %TWMT_RUNNER_SET%", new Dictionary<string, string?> { ["TWMT_RUNNER_SET"] = "value" });

        Assert.Equal(new[] { "value" }, result.Output);
    }

    [Fact]
    public async Task A_null_value_removes_the_variable()
    {
        const string name = "TWMT_RUNNER_REMOVE";
        const string command = $"if defined {name} (echo yes) else (echo no)";
        Environment.SetEnvironmentVariable(name, "inherited");
        try
        {
            Assert.Equal(new[] { "yes" }, (await Run(command)).Output);

            var result = await Run(command, new Dictionary<string, string?> { [name] = null });

            Assert.Equal(new[] { "no" }, result.Output);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public async Task The_child_gets_no_input()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Would wait forever for a line if the input stayed open; the exit code of "set /p" at the end of input is not 0.
        await Run("set /p x=", cancellation: timeout.Token);
    }

    [Fact]
    public async Task A_cancelled_token_does_not_start_the_program()
    {
        using var temp = new TempDir();
        var cancelled = new CancellationToken(canceled: true);

        // A program that does not exist would fail with another exception if the runner tried to start it.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new ProcessCommandRunner().RunAsync("twmt-no-such-program.exe", [], temp.Path, null, _ => { }, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new ProcessCommandRunner().RunAsync("cmd.exe", ["/c", "echo x> trace.txt"], temp.Path, null, _ => { }, cancelled));

        Assert.False(File.Exists(temp.File("trace.txt")));
    }

    [Fact]
    public async Task Cancelling_kills_the_whole_process_tree()
    {
        // The grandchild reports its own id, so that no process of anyone else is ever looked at.
        var id = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();
        var run = Run(
            "powershell -NoProfile -NonInteractive -Command $PID; Start-Sleep -Seconds 30",
            log: line =>
            {
                if (int.TryParse(line, out var value))
                {
                    id.TrySetResult(value);
                }
            },
            cancellation: cancel.Token);
        Process? grandchild = null;
        try
        {
            grandchild = Process.GetProcessById(await id.Task.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.False(grandchild.HasExited);
            var watch = Stopwatch.StartNew();

            cancel.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
            Assert.True(grandchild.WaitForExit(5000), "the grandchild is still running");
        }
        finally
        {
            cancel.Cancel();
            if (grandchild is { HasExited: false })
            {
                grandchild.Kill();
            }

            grandchild?.Dispose();
        }
    }

    private static Task<CommandResult> Run(
        string command,
        IReadOnlyDictionary<string, string?>? environment = null,
        Action<string>? log = null,
        CancellationToken cancellation = default) =>
        new ProcessCommandRunner().RunAsync("cmd.exe", ["/c", command], Path.GetTempPath(), environment, log ?? (_ => { }), cancellation);
}
