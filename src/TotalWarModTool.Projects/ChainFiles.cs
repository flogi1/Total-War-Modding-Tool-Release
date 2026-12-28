namespace TotalWarModTool.Projects;

public enum FolderReadStatus { Ok, Unreadable, TimedOut }

/// <summary>How reading one project folder went. <paramref name="Detail"/> is the technical text of an <see cref="FolderReadStatus.Unreadable"/> or <see cref="FolderReadStatus.TimedOut"/> read, null when it is Ok.</summary>
public sealed record FolderRead(FolderReadStatus Status, string? Detail)
{
    public static FolderRead Ok { get; } = new(FolderReadStatus.Ok, null);
}

/// <summary>
/// A source newer than the built pack: the newest file when one is newer, else the newest folder. <paramref name="RelativeFile"/> uses '\'
/// and is relative to the pack folder; a folder ends in '\' (<c>db\x\</c>), and the pack folder itself is <c>pack\</c>.
/// </summary>
public sealed record NewerSource(string RelativeFile, DateTime LastWriteTimeUtc);

/// <summary>
/// What the build chain needs to know about the disk: the built pack, whether a source file or folder is newer than it, and the installed
/// pack in the data folder. Only <see cref="Read"/> touches the disk; <see cref="BuildChain.Compute"/> is pure over this value.
/// </summary>
public sealed record ChainFiles(FolderRead PackFolder, FolderRead BuildFolder, InstalledPack? BuiltPack, NewerSource? NewerSource, InstalledPack? DataFile)
{
    /// <summary>The value for a read that did not finish in time: both folders are TimedOut with <paramref name="detail"/>, nothing else is known.</summary>
    public static ChainFiles TimedOut(string detail)
    {
        var timedOut = new FolderRead(FolderReadStatus.TimedOut, detail);
        return new ChainFiles(timedOut, timedOut, null, null, null);
    }

    /// <summary>
    /// Looks at pack\, build\&lt;<paramref name="packName"/>&gt; and the installed pack <paramref name="installedFileName"/> (the name the
    /// project list recorded; after a rename it is not <paramref name="packName"/>) in <paramref name="dataFolder"/>; the data file is
    /// skipped when either is null. Reads the disk but writes nothing and keeps no file list: only the newest source file and the newest
    /// folder are remembered (a delete, rename or restore moves only the time of its folder). Either makes the build older; the file is named
    /// when it is newer than the build, so a save names the saved file although the rename of its temp file moved the folder's time a little
    /// later. A folder that is a link or cannot be read is
    /// <see cref="FolderReadStatus.Unreadable"/> with the error text; a folder that does not exist is Ok and empty. Only
    /// <see cref="OperationCanceledException"/> (checked at the start and per folder) and argument errors are thrown.
    /// </summary>
    public static ChainFiles Read(string projectFolder, string packName, string? installedFileName, string? dataFolder, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(packName);
        cancellationToken.ThrowIfCancellationRequested();

        var (buildFolder, builtPack) = ReadBuild(Path.Combine(projectFolder, ProjectFile.BuildFolder), packName);
        var (packFolder, newestFile, newestFolder) = ReadPack(Path.Combine(projectFolder, ProjectFile.PackFolder), cancellationToken);

        // Strictly newer: a source with the write time of the pack was not changed after the build.
        bool IsNewer(NewerSource? source) => builtPack is not null && source is not null && source.LastWriteTimeUtc > builtPack.LastWriteTimeUtc;
        var newer = IsNewer(newestFile) ? newestFile : IsNewer(newestFolder) ? newestFolder : null;
        return new ChainFiles(packFolder, buildFolder, builtPack, newer, ReadDataFile(dataFolder, installedFileName));
    }

    private static (FolderRead Folder, InstalledPack? Pack) ReadBuild(string buildRoot, string packName)
    {
        if (ProjectFiles.IsLink(buildRoot))
        {
            return (new FolderRead(FolderReadStatus.Unreadable, "the build folder is a link"), null);
        }

        try
        {
            var built = new FileInfo(Path.Combine(buildRoot, packName));
            return (FolderRead.Ok, built.Exists ? new InstalledPack(packName, built.Length, built.LastWriteTimeUtc) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (new FolderRead(FolderReadStatus.Unreadable, ex.Message), null);
        }
    }

    /// <summary>
    /// Walks the pack folder folder by folder, not with a recursive enumeration: an unreadable sub folder must make the whole read
    /// Unreadable, not silently drop its files. Links and ignored files do not count, like in <see cref="ProjectFiles.List"/>; the write
    /// times of the pack folder and of every sub folder it walks do.
    /// </summary>
    private static (FolderRead Folder, NewerSource? NewestFile, NewerSource? NewestFolder) ReadPack(string packRoot, CancellationToken cancellationToken)
    {
        if (ProjectFiles.IsLink(packRoot))
        {
            return (new FolderRead(FolderReadStatus.Unreadable, "the pack folder is a link"), null, null);
        }

        // A file in place of the folder is not "missing": enumerating it below reports the error.
        if (!Directory.Exists(packRoot) && !File.Exists(packRoot))
        {
            return (FolderRead.Ok, null, null);
        }

        NewerSource? newestFile = null;
        NewerSource? newestFolder = null;
        var pending = new Stack<string>();
        pending.Push(string.Empty);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativeFolder = pending.Pop();
            var folder = relativeFolder.Length == 0 ? packRoot : Path.Combine(packRoot, relativeFolder);

            try
            {
                // A delete, rename or restore below pack\ leaves every file time alone but moves the time of its folder. The time is asked
                // from the folder itself: the copy in the listing of its parent is not updated when an entry of the folder is deleted.
                // The pack folder itself is named pack\, a sub folder ends in '\'.
                var info = new DirectoryInfo(folder);
                var folderName = (relativeFolder.Length == 0 ? ProjectFile.PackFolder : relativeFolder) + "\\";
                newestFolder = Newest(newestFolder, folderName, info.LastWriteTimeUtc);

                foreach (var entry in info.EnumerateFileSystemInfos())
                {
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        continue;
                    }

                    var relative = relativeFolder.Length == 0 ? entry.Name : relativeFolder + "\\" + entry.Name;
                    if (entry is DirectoryInfo)
                    {
                        pending.Push(relative);
                    }
                    else if (!ProjectFiles.IsIgnored(entry.Name, entry.Attributes))
                    {
                        newestFile = Newest(newestFile, relative, entry.LastWriteTimeUtc);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (new FolderRead(FolderReadStatus.Unreadable, ex.Message), null, null);
            }
        }

        return (FolderRead.Ok, newestFile, newestFolder);
    }

    // On the same write time the smaller path wins, so the answer does not depend on the order the disk lists the entries in.
    private static NewerSource Newest(NewerSource? newest, string relative, DateTime time) =>
        newest is null
        || time > newest.LastWriteTimeUtc
        || (time == newest.LastWriteTimeUtc && string.CompareOrdinal(relative, newest.RelativeFile) < 0)
            ? new NewerSource(relative, time)
            : newest;

    // The installed pack is looked for under the name it was installed with: after a rename of the project's pack the data folder still
    // holds the old name until the next install.
    private static InstalledPack? ReadDataFile(string? dataFolder, string? installedFileName)
    {
        if (dataFolder is null || installedFileName is null)
        {
            return null;
        }

        try
        {
            var file = new FileInfo(Path.Combine(dataFolder, installedFileName));
            return file.Exists ? new InstalledPack(installedFileName, file.Length, file.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // An unreadable data file is treated like a missing one: the chain then reports the install as unknown.
            return null;
        }
    }
}
