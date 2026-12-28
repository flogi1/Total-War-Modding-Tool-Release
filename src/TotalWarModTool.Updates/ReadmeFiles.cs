namespace TotalWarModTool.Updates;

/// <summary>Files for the user to read, in the folder <c>Readme</c> of the repository and of the program folder.</summary>
public static class ReadmeFiles
{
    /// <summary>Name of the folder.</summary>
    public const string Folder = "Readme";

    /// <summary>File name of the changelog.</summary>
    public const string ChangelogName = "Changelog.txt";

    /// <summary>Path of the changelog below <paramref name="baseDirectory"/>.</summary>
    public static string ChangelogIn(string baseDirectory) => Path.Combine(baseDirectory, Folder, ChangelogName);
}
