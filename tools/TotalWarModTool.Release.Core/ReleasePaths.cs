using TotalWarModTool.Updates;

namespace TotalWarModTool.Release;

/// <summary>Paths in the repository; <paramref name="Root"/> is the folder that contains the solution file.</summary>
public sealed record ReleasePaths(string Root)
{
    /// <summary>The file that holds the version.</summary>
    public string VersionFile => Path.Combine(Root, ReleaseProduct.VersionFile);

    /// <summary>The changelog.</summary>
    public string Changelog => ReadmeFiles.ChangelogIn(Root);

    /// <summary>Path of the changelog relative to the repository with "/", for git.</summary>
    public static string ChangelogRelative => ReadmeFiles.Folder + "/" + ReadmeFiles.ChangelogName;

    /// <summary>Folder of everything one run produces; the test feed has its own, so that it never deletes a real package.</summary>
    public string OutputFor(AppVersion version, bool localFeed) =>
        Path.Combine(Root, "release-output", localFeed ? $"{version}-feed" : version.ToString());

    /// <summary>Build artifacts of one run.</summary>
    public string BuildFolderFor(AppVersion version, bool localFeed) => Path.Combine(OutputFor(version, localFeed), "build");

    /// <summary>Publish output of one run, the content of the package.</summary>
    public string AppFolderFor(AppVersion version, bool localFeed) => Path.Combine(OutputFor(version, localFeed), "app");

    /// <summary>Walks up from the folder to the one that contains the solution file; null without a match.</summary>
    public static string? FindRoot(string startFolder)
    {
        for (var folder = new DirectoryInfo(Path.GetFullPath(startFolder)); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, ReleaseProduct.SolutionName)))
            {
                return folder.FullName;
            }
        }

        return null;
    }

    /// <summary>
    /// The newest source of the tool (<c>*.cs</c>, <c>*.csproj</c>, without bin/obj) that is newer than its exe, relative to the root with
    /// "/"; null when there is none. That includes the libraries Updates, Storage, Logging and Operations: all of them are compiled into the
    /// exe. Updates holds the public keys and the manifest format, and it references the others.
    /// </summary>
    public string? NewerToolSource(DateTime exeWriteUtc) =>
        ToolSourceFolders()
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Where(file => !IsBuildOutput(Path.GetRelativePath(Root, file)))
            .Where(file => File.GetLastWriteTimeUtc(file) > exeWriteUtc)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
            .FirstOrDefault();

    private IEnumerable<string> ToolSourceFolders()
    {
        var tools = Path.Combine(Root, "tools");
        if (Directory.Exists(tools))
        {
            // The signer is a program of its own.
            foreach (var folder in Directory.EnumerateDirectories(tools, "TotalWarModTool.Release*")
                         .Where(folder => !Path.GetFileName(folder).Equals("TotalWarModTool.ReleaseSigner", StringComparison.OrdinalIgnoreCase)))
            {
                yield return folder;
            }
        }

        yield return Path.Combine(Root, "src", "TotalWarModTool.Updates");
        yield return Path.Combine(Root, "src", "TotalWarModTool.Storage");
        yield return Path.Combine(Root, "src", "TotalWarModTool.Logging");
        yield return Path.Combine(Root, "src", "TotalWarModTool.Operations");
    }

    // Only below the root: the repository itself may lie in a folder of such a name.
    private static bool IsBuildOutput(string relativeFile) =>
        relativeFile.Split(Path.DirectorySeparatorChar).Any(part => part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase));
}
