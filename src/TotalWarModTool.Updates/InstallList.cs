namespace TotalWarModTool.Updates;

/// <summary>Reads <see cref="UpdateProduct.InstallListName"/>, which <see cref="ReleasePackaging.WriteInstallList"/> writes.</summary>
public static class InstallList
{
    /// <summary>
    /// The top level entries of an installation, always with the list itself, which it does not name. Null without a list. Unsafe names
    /// (paths, "..", the two folders of the updater) and repetitions are left out.
    /// </summary>
    public static IReadOnlyList<string>? Read(string folder)
    {
        var file = Path.Combine(folder, UpdateProduct.InstallListName);
        if (!File.Exists(file))
        {
            return null;
        }

        return File.ReadAllLines(file)
            .Select(line => line.Trim())
            .Where(name => IsSafe(name) && !Is(name, UpdateProduct.InstallListName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Append(UpdateProduct.InstallListName)
            .ToList();
    }

    /// <summary>
    /// Whether Windows takes the name of one file or folder as it is written. It drops dots and spaces at the end ("..." would be the
    /// folder itself), and ":" would name a hidden stream of another file.
    /// </summary>
    internal static bool IsPlainName(string name) =>
        name.Length > 0 && name[^1] is not ('.' or ' ') && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static bool IsSafe(string name) =>
        IsPlainName(name)
        && !Is(name, UpdatePaths.BackupFolderName) && !Is(name, UpdatePaths.FailedFolderName);

    private static bool Is(string name, string other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);
}
