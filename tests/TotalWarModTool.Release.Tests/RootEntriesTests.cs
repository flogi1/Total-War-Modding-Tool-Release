namespace TotalWarModTool.Release.Tests;

public sealed class RootEntriesTests
{
    [Fact]
    public void No_entry_is_in_both_lists()
    {
        Assert.Empty(RootEntries.Private.Intersect(RootEntries.Public, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Private_notes_are_private()
    {
        Assert.Equal(["docs", "Wissensbasis", "Backlog.txt", "CLAUDE.md"], RootEntries.Private);
    }

    [Fact]
    public void An_entry_in_neither_list_is_unknown()
    {
        Assert.Equal(["notes", "Docs"], RootEntries.Unknown(["src", "notes", "docs", "Docs"]));
    }

    [GitRepoFact]
    public async Task Every_tracked_root_entry_of_this_repository_is_known()
    {
        var result = await new ProcessCommandRunner().RunAsync("git", ["ls-files", "-z"], RepoRoot.Find(), null, _ => { }, CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        var entries = result.Output
            .SelectMany(line => line.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            .Select(file => file.Split('/')[0])
            .Distinct()
            .ToList();
        Assert.Contains("src", entries);
        Assert.Empty(RootEntries.Unknown(entries));
    }
}
