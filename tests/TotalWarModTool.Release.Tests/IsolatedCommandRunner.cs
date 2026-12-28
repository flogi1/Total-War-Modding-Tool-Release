namespace TotalWarModTool.Release.Tests;

/// <summary>
/// The real runner without the git settings of the machine: no GIT_DIR or GIT_WORK_TREE that would point git somewhere else, and empty
/// global and system configuration.
/// </summary>
internal sealed class IsolatedCommandRunner : ICommandRunner
{
    private static readonly Lazy<string> EmptyConfig = new(() =>
    {
        var file = Path.Combine(AppContext.BaseDirectory, "empty.gitconfig");
        File.WriteAllText(file, string.Empty);
        return file;
    });

    private readonly ProcessCommandRunner _real = new();

    public Task<CommandResult> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment,
        Action<string> log,
        CancellationToken cancellation)
    {
        var isolated = new Dictionary<string, string?>
        {
            ["GIT_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
            ["GIT_CONFIG_GLOBAL"] = EmptyConfig.Value,
            ["GIT_CONFIG_SYSTEM"] = EmptyConfig.Value,
        };
        foreach (var (key, value) in environment ?? new Dictionary<string, string?>())
        {
            isolated[key] = value;
        }

        return _real.RunAsync(program, arguments, workingDirectory, isolated, log, cancellation);
    }
}
