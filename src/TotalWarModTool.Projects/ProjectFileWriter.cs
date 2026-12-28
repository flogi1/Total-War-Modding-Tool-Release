using System.Text;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Projects;

/// <summary>Why <see cref="ProjectFileWriter.WriteText"/> did not write.</summary>
public enum FileWriteProblem
{
    /// <summary>The file was written.</summary>
    None,

    /// <summary>The path is empty, rooted, has a '..' segment or is otherwise not a plain file path below the pack folder. Nothing was touched.</summary>
    UnsafePath,

    /// <summary>The pack folder, a folder on the way or the file itself is a link. Nothing was written.</summary>
    Link,

    /// <summary>The existing file could not be replaced (held open by another program, or read-only). The old file is unchanged.</summary>
    Locked,

    /// <summary>Anything else: the folder of the file is missing, the temp file could not be written, the target is a folder.</summary>
    Failed,
}

/// <summary>
/// The outcome of a write. <paramref name="Fingerprint"/> is the state of the file right after the write (Problem None), otherwise null.
/// <paramref name="Detail"/> is short technical English and null on success.
/// </summary>
public sealed record FileWriteResult(FileWriteProblem Problem, string? Detail, FileFingerprint? Fingerprint);

/// <summary>What <see cref="ProjectFileWriter.Probe"/> found.</summary>
public enum FileProbeState
{
    /// <summary>The file exists; the fingerprint is set.</summary>
    Present,

    /// <summary>The file does not exist (nor a folder on the way).</summary>
    Missing,

    /// <summary>It cannot be told: unsafe path, a link on the way, a folder in the place of the file, or a file system error.</summary>
    Unknown,
}

/// <summary>The outcome of <see cref="ProjectFileWriter.Probe"/>. <paramref name="Fingerprint"/> is set for Present only; <paramref name="Detail"/> (short technical English) for Unknown only.</summary>
public sealed record FileProbe(FileProbeState State, FileFingerprint? Fingerprint, string? Detail);

/// <summary>
/// Writes one text file below the pack folder of a mod project: atomically, never outside the pack folder and never through a link.
/// This is the only door by which the editing features write a project file.
/// </summary>
public static class ProjectFileWriter
{
    // Strict on purpose: a lone surrogate is an error, never a U+FFFD in the file.
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Writes <paramref name="text"/> as UTF-8 without BOM to pack\&lt;relativeFile&gt; of the project, atomically (temp file next to the
    /// target, then replace). The text is written as it comes, line endings included; text that is not well-formed UTF-16 (a lone
    /// surrogate) is refused as <see cref="FileWriteProblem.Failed"/>. The path is checked by <see cref="PackFolderPaths.ResolveForWrite"/>.
    /// The folder of the file must exist; no folder is created (see the overload with createFolder). A missing file is created. The temp file is created new (a file that
    /// already has that name is never overwritten or deleted; another name is tried). Never throws for the file system; only argument
    /// errors are thrown. In every case other than success the old file is unchanged and no temp file of this write is left.
    /// </summary>
    public static FileWriteResult WriteText(string projectFolder, string relativeFile, string text) =>
        WriteText(projectFolder, relativeFile, text, ProjectTempFiles.NewSuffix);

    /// <summary>
    /// As the overload without the flag; with <paramref name="createFolder"/> a missing folder of the file is created first, below an
    /// existing pack folder only (the pack folder itself is never created) and never through a link. For "create again" of a deleted file:
    /// Git removes empty folders, so the folder of a deleted file is often gone too.
    /// </summary>
    public static FileWriteResult WriteText(string projectFolder, string relativeFile, string text, bool createFolder) =>
        WriteText(projectFolder, relativeFile, text, ProjectTempFiles.NewSuffix, createFolder);

    /// <summary>The overload with the source of the 8-character temp name part, so that a test can provoke a name collision.</summary>
    internal static FileWriteResult WriteText(string projectFolder, string relativeFile, string text, Func<string> tempSuffix,
        bool createFolder = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFolder);
        ArgumentNullException.ThrowIfNull(relativeFile);
        ArgumentNullException.ThrowIfNull(text);

        var check = PackFolderPaths.ResolveForWrite(projectFolder, relativeFile);
        if (check.Problem == PackPathProblem.UnsafePath)
        {
            return Failure(FileWriteProblem.UnsafePath, check.Detail);
        }

        if (check.Problem == PackPathProblem.Link)
        {
            return Failure(FileWriteProblem.Link, check.Detail ?? $"links are not supported: the path passes through the link '{check.LinkPath}'");
        }

        byte[] bytes;
        try
        {
            bytes = Utf8NoBom.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return Failure(FileWriteProblem.Failed, "the text is not well-formed UTF-16 (it has an unpaired surrogate character); nothing was written");
        }

        var target = check.FullPath!;
        var directory = Path.GetDirectoryName(target)!;
        if (createFolder && !Directory.Exists(directory) && Directory.Exists(Path.Combine(projectFolder, ProjectFile.PackFolder)))
        {
            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return Failure(FileWriteProblem.Failed, "the folder of the file could not be created: " + ex.Message);
            }

            // Looked at again: the folders exist now, and none of them may be a link.
            if (PackFolderPaths.ResolveForWrite(projectFolder, relativeFile) is { Problem: not PackPathProblem.None } after)
            {
                return Failure(FileWriteProblem.Link, after.Detail ?? $"links are not supported: the path passes through the link '{after.LinkPath}'");
            }
        }

        if (!Directory.Exists(directory))
        {
            return Failure(FileWriteProblem.Failed, "the folder of the file does not exist: " + Path.GetRelativePath(projectFolder, directory));
        }

        string? temp = null;   // set only for a temp file that this call created: only that one is ever deleted
        var replaced = false;
        try
        {
            try
            {
                temp = ProjectTempFiles.Create(target, bytes, tempSuffix);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return Failure(FileWriteProblem.Failed, "the temp file could not be written: " + ex.Message);
            }

            if (temp is null)
            {
                return Failure(FileWriteProblem.Failed, "no free name for the temp file was found");
            }

            try
            {
                AtomicFile.Replace(temp, target);
                replaced = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Held open or read-only: the file exists and cannot be replaced. Anything else (a folder in its place) is a failure.
                return Failure(File.Exists(target) ? FileWriteProblem.Locked : FileWriteProblem.Failed, "the file could not be replaced: " + ex.Message);
            }
        }
        finally
        {
            if (temp is not null && !replaced)
            {
                ProjectTempFiles.TryDelete(temp);   // best effort; the problem that is reported is the one that matters
            }
        }

        return new FileWriteResult(FileWriteProblem.None, null, FileFingerprint.TryReadWithHash(target));
    }

    /// <summary>
    /// The fingerprint of pack\&lt;relativeFile&gt;, or null when the file does not exist or cannot be asked. Also null for an unsafe path
    /// (<see cref="PackFolderPaths.ResolveForWrite"/>) or a path through a link: nothing is read through a link.
    /// </summary>
    public static FileFingerprint? Fingerprint(string projectFolder, string relativeFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFolder);
        ArgumentNullException.ThrowIfNull(relativeFile);

        var check = PackFolderPaths.ResolveForWrite(projectFolder, relativeFile);
        return check.Problem == PackPathProblem.None ? FileFingerprint.TryReadWithHash(check.FullPath!) : null;
    }

    /// <summary>
    /// Like <see cref="Fingerprint"/>, but tells "the file is not there" from "it cannot be told". Only argument errors are thrown.
    /// </summary>
    /// <returns>
    /// <see cref="FileProbeState.Present"/> with the fingerprint; <see cref="FileProbeState.Missing"/> when the file, a folder on the way or the
    /// pack folder does not exist; <see cref="FileProbeState.Unknown"/> for an unsafe path, a path through a link, a folder in the place of the
    /// file, or any file system error (access denied, other IO error), with a short technical English detail.
    /// </returns>
    public static FileProbe Probe(string projectFolder, string relativeFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFolder);
        ArgumentNullException.ThrowIfNull(relativeFile);

        var check = PackFolderPaths.ResolveForWrite(projectFolder, relativeFile);
        if (check.Problem == PackPathProblem.UnsafePath)
        {
            return new FileProbe(FileProbeState.Unknown, null, check.Detail ?? "the path is not a plain file path below the pack folder");
        }

        if (check.Problem == PackPathProblem.Link)
        {
            return new FileProbe(FileProbeState.Unknown, null, check.Detail ?? $"links are not supported: the path passes through the link '{check.LinkPath}'");
        }

        var path = check.FullPath!;
        try
        {
            var info = new FileInfo(path);
            if (info.Exists)
            {
                var fingerprint = FileFingerprint.TryReadWithHash(path);
                if (fingerprint is not null)
                {
                    return new FileProbe(FileProbeState.Present, fingerprint, null);
                }

                // The file is there but its content cannot be hashed (locked exclusively, access denied): unknown, never missing. If it
                // vanished in between, the attribute read below says so.
                File.GetAttributes(path);
                return new FileProbe(FileProbeState.Unknown, null, "the file content cannot be read (the file may be locked by another program)");
            }

            // FileInfo.Exists is false for every error too, so the reason is asked for: only "not found" means missing.
            File.GetAttributes(path);
            return Directory.Exists(path)
                ? new FileProbe(FileProbeState.Unknown, null, "a folder is in the place of the file")
                : new FileProbe(FileProbeState.Unknown, null, "the file state changed while it was asked");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new FileProbe(FileProbeState.Missing, null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new FileProbe(FileProbeState.Unknown, null, "the file cannot be asked: " + ex.Message);
        }
    }

    /// <summary>
    /// Runs <paramref name="read"/> (which reads pack\&lt;relativeFile&gt;) between two fingerprints of the file, so that the fingerprint that
    /// is remembered for what was read is one that the file really had while it was read. The first fingerprint is taken before
    /// <paramref name="read"/>, the second after it. When they are equal and not null, <c>Known</c> is that fingerprint. Otherwise the read
    /// is repeated once (at most two reads in all); if the file still changed (or cannot be fingerprinted), <c>Known</c> is null and
    /// <c>Value</c> is the result of the second read. The fingerprints (a hash of the content) are taken on the calling thread, and the method
    /// completes synchronously when <paramref name="read"/> does: call it from a pool thread when the file may be large.
    /// Only argument errors and what <paramref name="read"/> throws are thrown.
    /// </summary>
    public static async Task<(T Value, FileFingerprint? Known)> ReadStableAsync<T>(string projectFolder, string relativeFile, Func<Task<T>> read)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFolder);
        ArgumentNullException.ThrowIfNull(relativeFile);
        ArgumentNullException.ThrowIfNull(read);

        T value = default!;
        for (var attempt = 1; ; attempt++)
        {
            var before = Fingerprint(projectFolder, relativeFile);
            value = await read();
            var after = Fingerprint(projectFolder, relativeFile);
            if (after is not null && Equals(before, after))
            {
                return (value, after);
            }

            // The file changed while it was read (or cannot be fingerprinted): one more read, never more than two.
            if (attempt == 2)
            {
                return (value, null);
            }
        }
    }

    private static FileWriteResult Failure(FileWriteProblem problem, string? detail) => new(problem, detail, null);
}
