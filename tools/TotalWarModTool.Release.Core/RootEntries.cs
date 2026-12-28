namespace TotalWarModTool.Release;

/// <summary>Every tracked entry of the root folder is in exactly one list. An unknown one stops the release until somebody decided.</summary>
public static class RootEntries
{
    /// <summary>Entries that stay in the private repository.</summary>
    public static readonly IReadOnlyList<string> Private = ["docs", "Wissensbasis", "Backlog.txt", "CLAUDE.md"];

    /// <summary>Entries that become public.</summary>
    public static readonly IReadOnlyList<string> Public =
    [
        ".gitattributes",
        ".gitignore",
        "Directory.Build.props",
        "Directory.Packages.props",
        "LICENSE",
        "README.md",
        "Readme",
        "THIRD-PARTY-NOTICES.md",
        "TotalWarModTool.slnx",
        "build-release-tool.bat",
        "build.bat",
        "locales",
        "profiles",
        "run.bat",
        "schemas",
        "src",
        "test.bat",
        "tests",
        "tools",
    ];

    /// <summary>The entries that are in neither list; the comparison is ordinal.</summary>
    public static IReadOnlyList<string> Unknown(IEnumerable<string> entries) =>
        entries.Where(entry => !Private.Contains(entry, StringComparer.Ordinal) && !Public.Contains(entry, StringComparer.Ordinal)).ToList();
}
