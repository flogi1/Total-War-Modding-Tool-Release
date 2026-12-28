using TotalWarModTool.Launch;

namespace TotalWarModTool.App.Tests;

/// <summary>Records the start requests and answers with canned values; no process is ever started.</summary>
public sealed class FakeProcessRunner : IProcessRunner
{
    public HashSet<string> Running { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public ProcessStart NextStart { get; set; } = new(true, null, null);

    public List<(string ExecutablePath, string Argument, string WorkingDirectory, TimeSpan EarlyExitWindow)> Calls { get; } = [];

    public bool IsRunning(string processName) => Running.Contains(processName);

    public ProcessStart StartDetached(string executablePath, string argument, string workingDirectory, TimeSpan earlyExitWindow)
    {
        Calls.Add((executablePath, argument, workingDirectory, earlyExitWindow));
        return NextStart;
    }
}
