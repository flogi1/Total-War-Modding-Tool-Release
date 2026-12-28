using System.Text;
using TotalWarModTool.Updates;

namespace TotalWarModTool.Release.Tests;

/// <summary>One call as the fake runner saw it.</summary>
internal sealed record FakeCall(string Program, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string?>? Environment)
{
    public string Line => string.Join(' ', Arguments.Prepend(Program));
}

/// <summary>
/// Answers selected calls itself. All other git calls go to the real runner, unless the fake is <c>offline</c>. Every other program is never
/// started: it succeeds without output, and <c>dotnet publish</c> writes an exe, a PDB and the update library into its output folder. The real git
/// is only started in a folder below <see cref="GitFolders"/>, so that a mistake cannot reach the real repository.
/// </summary>
internal sealed class FakeCommandRunner(Func<IReadOnlyList<string>, CommandResult?>? answer = null, bool offline = false) : ICommandRunner
{
    private readonly IsolatedCommandRunner _real = new();

    /// <summary>Asked first, with the program.</summary>
    public Func<string, IReadOnlyList<string>, CommandResult?>? Respond { get; set; }

    /// <summary>Where the real git may run; by default anywhere in the temp folder.</summary>
    public IReadOnlyList<string> GitFolders { get; set; } = [Path.GetTempPath()];

    /// <summary>The PDB that the fake publish writes.</summary>
    public byte[] AppPdb { get; set; } = TestPdb.Create("/_/src/App.cs");

    /// <summary>The keys inside the update library that the fake publish writes.</summary>
    public IReadOnlyList<string> AppKeys { get; set; } = [TestKeys.PublicKey];

    public List<FakeCall> Calls { get; } = [];

    /// <summary>Every <c>GIT_INDEX_FILE</c> that was handed to a call.</summary>
    public HashSet<string> IndexFiles { get; } = [];

    /// <summary>Every folder a tree was exported to.</summary>
    public HashSet<string> ExportFolders { get; } = [];

    public async Task<CommandResult> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment,
        Action<string> log,
        CancellationToken cancellation)
    {
        Calls.Add(new FakeCall(program, arguments.ToList(), environment));
        if (environment is not null && environment.TryGetValue("GIT_INDEX_FILE", out var index) && index is not null)
        {
            IndexFiles.Add(index);
        }

        if (arguments.FirstOrDefault(argument => argument.StartsWith("--prefix=", StringComparison.Ordinal)) is { } prefix)
        {
            ExportFolders.Add(prefix["--prefix=".Length..]);
        }

        if ((Respond?.Invoke(program, arguments) ?? answer?.Invoke(arguments)) is { } result)
        {
            return result;
        }

        if (program == "git" && !offline)
        {
            var folder = Path.GetFullPath(workingDirectory) + Path.DirectorySeparatorChar;
            if (!GitFolders.Any(allowed => folder.StartsWith(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(allowed)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"A test must not run git in {workingDirectory}.");
            }

            return await _real.RunAsync(program, arguments, workingDirectory, environment, log, cancellation);
        }

        if (program == "dotnet" && arguments[0] == "publish")
        {
            var output = arguments[arguments.ToList().IndexOf("-o") + 1];
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, UpdateProduct.ExecutableName), "exe");
            File.WriteAllBytes(Path.Combine(output, Path.ChangeExtension(UpdateProduct.ExecutableName, ".pdb")), AppPdb);
            File.WriteAllBytes(Path.Combine(output, "TotalWarModTool.Updates.dll"), Encoding.Unicode.GetBytes(string.Join('\0', AppKeys)));
        }

        return new CommandResult(0, []);
    }
}
