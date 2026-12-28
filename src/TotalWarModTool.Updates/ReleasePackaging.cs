using System.IO.Compression;

namespace TotalWarModTool.Updates;

/// <summary>Builds the release package from a publish folder.</summary>
public static class ReleasePackaging
{
    /// <summary>
    /// Writes <see cref="UpdateProduct.InstallListName"/>: the top level entries of the publish folder. An update moves and deletes only
    /// these entries in the program folder, so files the user put there are never lost.
    /// </summary>
    public static void WriteInstallList(string folder)
    {
        var names = Directory.EnumerateFileSystemEntries(folder)
            .Select(entry => Path.GetFileName(entry))
            .Where(name => !string.Equals(name, UpdateProduct.InstallListName, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        File.WriteAllLines(Path.Combine(folder, UpdateProduct.InstallListName), names);
    }

    /// <summary>Writes the file list, then puts the content of <paramref name="folder"/> directly into the ZIP root (entries separated by "/").</summary>
    public static void CreateZip(string folder, string zipPath)
    {
        WriteInstallList(folder);
        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        ZipFile.CreateFromDirectory(folder, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
    }
}
