namespace TotalWarModTool.Launch;

/// <summary>
/// Result of <see cref="IProcessRunner.StartDetached"/>. <see cref="Started"/> is false when the process ended within the early-exit
/// window (<see cref="EarlyExitCode"/> is set, whatever the code) or could not be started at all (<see cref="Error"/> is set).
/// Which exit codes count as a failure is decided by the caller, not by the runner.
/// </summary>
public sealed record ProcessStart(bool Started, int? EarlyExitCode, string? Error);

/// <summary>The outside world of the game launch: looking for running processes and starting the game.</summary>
public interface IProcessRunner
{
    /// <summary>True when a process with this name is running. <paramref name="processName"/> is given without ".exe".</summary>
    bool IsRunning(string processName);

    /// <summary>
    /// Starts <paramref name="executablePath"/> with the single command line argument <paramref name="argument"/>, detached:
    /// <c>UseShellExecute</c> false, the working directory as given, no window hiding (the game has its own window; the general
    /// "no window" rule for child processes does not apply here), no output redirection, and the process is not tracked beyond
    /// the early-exit window. If it ends within <paramref name="earlyExitWindow"/>, the result is not started and carries the exit
    /// code, every code including 0 (the caller judges the code); an exception while starting is reported as the error text.
    /// </summary>
    ProcessStart StartDetached(string executablePath, string argument, string workingDirectory, TimeSpan earlyExitWindow);
}
