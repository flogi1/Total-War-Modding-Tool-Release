namespace TotalWarModTool.Updates.Tests;

/// <summary>Processes that exist only as numbers. The first program that is started gets <see cref="FirstPid"/>.</summary>
internal sealed class FakeProcessControl : IProcessControl
{
    public const int FirstPid = 1001;

    /// <summary>The open windows of the program folder.</summary>
    public List<int> InFolder { get; } = [];

    /// <summary>Everything else that has not ended.</summary>
    public HashSet<int> Running { get; } = [];

    /// <summary>Every attempt, also one that failed.</summary>
    public List<(string Exe, IReadOnlyList<string> Args)> Started { get; } = [];

    public List<int> Killed { get; } = [];

    public List<string> SearchedFolders { get; } = [];

    public Action? OnFind { get; set; }

    public Action? OnHasExited { get; set; }

    /// <summary>What the new version does right after its start. If it throws, the start has failed.</summary>
    public Action<int>? OnStartNew { get; set; }

    public Action<int>? OnStartOld { get; set; }

    /// <summary>Instead of ending the process.</summary>
    public Action<int>? OnKill { get; set; }

    public IReadOnlyList<int> FindInFolder(string folder, int ownPid)
    {
        Assert.Equal(Environment.ProcessId, ownPid);
        SearchedFolders.Add(folder);
        OnFind?.Invoke();
        return InFolder.ToList();
    }

    public bool HasExited(int pid)
    {
        OnHasExited?.Invoke();
        return !Running.Contains(pid);
    }

    public void Kill(int pid)
    {
        Killed.Add(pid);
        if (OnKill is null)
        {
            Running.Remove(pid);
        }
        else
        {
            OnKill(pid);
        }
    }

    public int Start(string exe, IReadOnlyList<string> args)
    {
        Started.Add((exe, args));
        var pid = FirstPid + Started.Count - 1;
        Running.Add(pid);
        (args.Contains(UpdateStartArguments.Applied) ? OnStartNew : OnStartOld)?.Invoke(pid);
        return pid;
    }
}
