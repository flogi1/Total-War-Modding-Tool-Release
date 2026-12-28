using TotalWarModTool.Updates;

namespace TotalWarModTool.App.Tests;

/// <summary>Records every start instead of starting anything, and throws where a test says so. Nothing runs from any folder.</summary>
internal sealed class FakeProcessControl : IProcessControl
{
    /// <summary>Every attempt, also one that failed.</summary>
    public List<(string Exe, IReadOnlyList<string> Args)> Started { get; } = [];

    /// <summary>Called with the number of the attempt (from 1). If it throws, that start has failed.</summary>
    public Action<int>? OnStart { get; set; }

    public int Start(string exe, IReadOnlyList<string> args)
    {
        Started.Add((exe, args));
        OnStart?.Invoke(Started.Count);
        return 1000 + Started.Count;
    }

    public IReadOnlyList<int> FindInFolder(string folder, int ownPid) => [];

    public bool HasExited(int pid) => throw new NotSupportedException();

    public void Kill(int pid) => throw new NotSupportedException();
}
