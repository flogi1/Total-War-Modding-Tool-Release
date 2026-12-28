using TotalWarModTool.PackFiles;
using TotalWarModTool.Projects;

namespace TotalWarModTool.ProjectCheck;

/// <summary>
/// The files of project folders as they were when read: path, size and write time of every file the build would pack, the folders that
/// could not be listed, and whether pack\ was there. Equal when nothing of that changed. Does not notice a change that keeps size and time.
/// </summary>
public sealed class CheckedFiles : IEquatable<CheckedFiles>
{
    private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    // One line per fact, sorted. '|' cannot be part of a Windows path, so lines of different kinds never match each other.
    private readonly string[] _lines;

    private CheckedFiles(string[] lines) => _lines = lines;

    /// <summary>Reads the disk, never throws for file problems. OperationCanceledException leaves it.</summary>
    public static CheckedFiles Read(IReadOnlyList<string> projectFolders, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var lines = new List<string>();
        foreach (var folder in projectFolders)
        {
            var list = ProjectFiles.List(folder, cancellationToken);
            lines.Add($"{folder}|{(list.PackFolderExists ? "pack" : "no pack")}");

            // Without the detail: it is a system message and says nothing about the files.
            lines.AddRange(list.Problems.Select(p => $"{folder}|problem|{p.RelativePath}"));

            foreach (var file in list.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.Combine(folder, ProjectFile.PackFolder, file.RelativeFile);
                var print = FileFingerprint.TryRead(path);
                lines.Add(print is null ? $"{path}|unreadable" : $"{path}|{print.Length}|{print.LastWriteTimeUtc.Ticks}");
            }
        }

        lines.Sort(Comparer);
        return new CheckedFiles([.. lines]);
    }

    public bool Equals(CheckedFiles? other) => other is not null && _lines.SequenceEqual(other._lines, Comparer);

    public override bool Equals(object? obj) => Equals(obj as CheckedFiles);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var line in _lines)
        {
            hash.Add(line, Comparer);
        }

        return hash.ToHashCode();
    }
}
