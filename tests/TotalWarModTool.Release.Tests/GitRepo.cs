namespace TotalWarModTool.Release.Tests;

/// <summary>A real git repository in a temp folder that does not depend on the git settings of the machine.</summary>
internal sealed class GitRepo : IDisposable
{
    private readonly TempDir _dir = new();

    public GitRepo()
    {
        // Without the sample files of the template, and the settings written directly: every git process costs time.
        Git("init", "-q", "--template=", "-b", "main");
        File.AppendAllText(
            Path.Combine(Root, ".git", "config"),
            "[user]\n\tname = Privat\n\temail = privat@example.com\n[core]\n\tautocrlf = false\n");
    }

    public string Root => _dir.Path;

    public ICommandRunner Runner { get; } = new IsolatedCommandRunner();

    public void Write(string relative, string content)
    {
        var file = _dir.File(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    public void Commit(string message)
    {
        Git("add", "-A");
        Git("commit", "-q", "-m", message);
    }

    public IReadOnlyList<string> Git(params string[] arguments)
    {
        var result = Runner.RunAsync("git", arguments, Root, null, _ => { }, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(result.ExitCode == 0, $"git {string.Join(' ', arguments)} → {result.ExitCode}");
        return result.Output;
    }

    public void Dispose()
    {
        // Git makes its objects read-only.
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        _dir.Dispose();
    }
}
