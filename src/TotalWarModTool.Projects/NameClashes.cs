using TotalWarModTool.PackFiles;

namespace TotalWarModTool.Projects;

/// <summary>
/// Finds names that cannot exist next to each other on disk, ignoring case: the same file twice, or a file with the name of a folder.
/// Only paths that were added count. Paths use '/'.
/// </summary>
/// <remarks>
/// A pack can have paths with a hundred folders each, so not every folder is kept: a folder clashes only if a file can have its name, and
/// those names are known from the entries. That keeps at most as many folders as there are entries.
/// </remarks>
/// <param name="entries">All entries of the pack. Every added path is the path of one of them, or its text form.</param>
internal sealed class NameClashes(IReadOnlyList<PackEntry> entries)
{
    private readonly HashSet<string> _entryPaths = new(entries.Select(entry => entry.Path), StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

    // Each folder that a file can have the name of, with the first file below it.
    private readonly Dictionary<string, string> _folders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why the file cannot be added, or null when it can.</summary>
    public string? Reason(string path)
    {
        if (_files.TryGetValue(path, out var same))
        {
            return $"duplicate of '{same}'";
        }

        if (_folders.TryGetValue(path, out var child))
        {
            return $"'{child}' is a file and a folder";
        }

        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            if (_files.TryGetValue(path[..slash], out var parentFile))
            {
                return $"'{parentFile}' is a file and a folder";
            }
        }

        return null;
    }

    public void Add(string path)
    {
        _files[path] = path;
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            var folder = path[..slash];
            if (CanBeFile(folder))
            {
                _folders.TryAdd(folder, path);
            }
        }
    }

    // A table or loc file is written under the path of its entry with an extension.
    private bool CanBeFile(string folder) =>
        _entryPaths.Contains(folder)
        || (folder.EndsWith(ProjectLayout.TextExtension, StringComparison.OrdinalIgnoreCase)
            && _entryPaths.Contains(folder[..^ProjectLayout.TextExtension.Length]));
}
