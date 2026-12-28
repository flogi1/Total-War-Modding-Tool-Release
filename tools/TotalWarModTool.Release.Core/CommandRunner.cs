using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace TotalWarModTool.Release;

/// <summary>Result of a program call: exit code and the lines of the standard output.</summary>
public sealed record CommandResult(int ExitCode, IReadOnlyList<string> Output);

/// <summary>Starts external programs (git, dotnet, gh). Tests use a fake.</summary>
public interface ICommandRunner
{
    /// <summary>
    /// <paramref name="log"/> receives standard output and error output line by line, never from two threads at once.
    /// <paramref name="environment"/> is applied on top of the own environment; a null value removes the variable. The standard input of the
    /// program is closed. Cancelling ends the process together with its child processes and throws <see cref="OperationCanceledException"/>;
    /// with an already cancelled token the program is not started.
    /// </summary>
    Task<CommandResult> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment,
        Action<string> log,
        CancellationToken cancellation);
}

/// <summary>Runs programs as child processes without a window.</summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    /// <inheritdoc />
    public async Task<CommandResult> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment,
        Action<string> log,
        CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in environment ?? new Dictionary<string, string?>())
        {
            if (value is null)
            {
                start.Environment.Remove(key);
            }
            else
            {
                start.Environment[key] = value;
            }
        }

        cancellation.ThrowIfCancellationRequested();

        // Also the lock for the log: the two readers call it from their own threads.
        var output = new List<string>();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is { } line)
            {
                lock (output)
                {
                    output.Add(line);
                    log(line);
                }
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { } line)
            {
                lock (output)
                {
                    log(line);
                }
            }
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            // Nothing is ever typed: a program that asks a question gets the end of input instead of waiting forever.
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The program has already ended and the pipe is gone.
        }

        try
        {
            await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            catch (InvalidOperationException)
            {
                // Already ended.
            }
            catch (Exception exception) when (exception is AggregateException or Win32Exception)
            {
                // The cancellation stays the result; the user only has to know that something may be left over.
                lock (output)
                {
                    log($"Abbruch: Ein Kindprozess von {program} läuft möglicherweise noch ({exception.Message}).");
                }
            }

            throw;
        }

        // Collect the lines the asynchronous readers still hold after the end.
        process.WaitForExit();
        lock (output)
        {
            return new CommandResult(process.ExitCode, output.ToList());
        }
    }
}
