using System.IO.Compression;
using System.Text;
using TotalWarModTool.Logging;
using TotalWarModTool.Operations;

namespace TotalWarModTool.Updates;

/// <summary>Ready to be applied. Keeps the lock of the installation until it is disposed or the process ends.</summary>
public sealed class PreparedUpdate : IDisposable
{
    private readonly UpdateLock _lock;

    internal PreparedUpdate(AppVersion version, string stagingFolder, UpdateLock updateLock)
    {
        Version = version;
        StagingFolder = stagingFolder;
        _lock = updateLock;
    }

    public AppVersion Version { get; }

    public string StagingFolder { get; }

    public void Dispose() => _lock.Dispose();
}

/// <summary>Either an update or the problem; Detail is for the log.</summary>
public sealed record PrepareResult(PreparedUpdate? Update, UpdateProblem Problem, string? Detail = null);

/// <summary>
/// Prepares an update: loads manifest and signature, checks the signature and the rules, loads and checks the ZIP and only then
/// extracts it to the staging folder. Nothing from the download is run.
/// </summary>
public sealed class UpdatePreparer(
    UpdateDownloader downloader, UpdatePaths paths, IReadOnlyList<string> publicKeys, bool allowTestPackages, IAppLog log)
{
    private const int MaxSmallFileBytes = 64 * 1024;

    /// <summary>Takes the lock of the installation and hands it to the result. Throws only when cancelled; a verified ZIP stays then, a half extracted folder does not.</summary>
    public async Task<PrepareResult> PrepareAsync(
        ReleaseInfo release, AppVersion installed, IProgress<OperationProgress>? progress, CancellationToken cancellation)
    {
        log.Info($"Preparing update {release.TagName} (installed {installed}).");
        UpdateLock? updateLock = null;
        var handedOver = false;
        try
        {
            // Before the lock: it cannot tell a folder that cannot be created from a lock that somebody else holds.
            Directory.CreateDirectory(paths.OwnFolder);
            updateLock = UpdateLock.TryAcquire(paths);
            if (updateLock is null)
            {
                return Refused(UpdateProblem.AlreadyRunning);
            }

            var result = await PrepareLockedAsync(release, installed, updateLock, progress, cancellation).ConfigureAwait(false);
            handedOver = result.Update is not null;
            return result;
        }
        catch (HttpRequestException ex)
        {
            log.Warn("Download failed: " + ex.Message);
            return new PrepareResult(null, UpdateProblem.Network, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("File error while preparing the update.", ex);
            return new PrepareResult(null, UpdateProblem.FileError, ex.Message);
        }
        catch (InvalidDataException ex)
        {
            log.Error("The package cannot be read.", ex);
            return new PrepareResult(null, UpdateProblem.InvalidPackage, ex.Message);
        }
        finally
        {
            if (!handedOver)
            {
                updateLock?.Dispose();
            }
        }
    }

    private async Task<PrepareResult> PrepareLockedAsync(ReleaseInfo release, AppVersion installed, UpdateLock updateLock,
        IProgress<OperationProgress>? progress, CancellationToken cancellation)
    {
        if (publicKeys.All(string.IsNullOrWhiteSpace)
            || release.FindAsset(UpdateProduct.ManifestName) is not { } manifestAsset
            || release.FindAsset(UpdateProduct.SignatureName) is not { } signatureAsset)
        {
            return Refused(UpdateProblem.NoSignedPackage);
        }

        var manifestBytes = await downloader.GetSmallAsync(manifestAsset.DownloadUrl, MaxSmallFileBytes, cancellation)
            .ConfigureAwait(false);
        var signatureBytes = await downloader.GetSmallAsync(signatureAsset.DownloadUrl, MaxSmallFileBytes, cancellation)
            .ConfigureAwait(false);
        if (manifestBytes is null || signatureBytes is null)
        {
            return Refused(UpdateProblem.InvalidManifest);
        }

        if (!ManifestSignature.Verify(manifestBytes, Encoding.ASCII.GetString(signatureBytes), publicKeys))
        {
            return Refused(UpdateProblem.BadSignature);
        }

        if (UpdateManifest.Parse(manifestBytes) is not { } manifest)
        {
            return Refused(UpdateProblem.InvalidManifest);
        }

        var problem = manifest.Check(release, installed, allowTestPackages);
        if (problem != UpdateProblem.None)
        {
            return Refused(problem);
        }

        var zipFile = Path.Combine(paths.DownloadFolder(manifest.Version), manifest.Asset);
        var download = await downloader.DownloadFileAsync(release.FindAsset(manifest.Asset)!.DownloadUrl, zipFile, manifest.Size,
            manifest.Sha256, progress, cancellation).ConfigureAwait(false);
        if (download != DownloadResult.Ok)
        {
            return Refused(download == DownloadResult.HashMismatch ? UpdateProblem.HashMismatch : UpdateProblem.SizeMismatch);
        }

        var staging = paths.StagingFolder(manifest.Version);
        if (!await Task.Run(() => TryExtract(zipFile, staging, progress, cancellation), cancellation).ConfigureAwait(false))
        {
            return Refused(UpdateProblem.InvalidPackage);
        }

        log.Info("Update prepared in " + staging);
        return new PrepareResult(new PreparedUpdate(manifest.Version, staging, updateLock), UpdateProblem.None);
    }

    private PrepareResult Refused(UpdateProblem problem)
    {
        log.Warn($"Update refused: {problem}.");
        return new PrepareResult(null, problem);
    }

    /// <summary>
    /// Extracts to <c>staging.new</c> and renames it to <paramref name="staging"/> once its content is checked, so that the staging
    /// folder is complete or missing. False if the content is not an installation.
    /// </summary>
    private bool TryExtract(string zipFile, string staging, IProgress<OperationProgress>? progress, CancellationToken cancellation)
    {
        var fresh = staging + ".new";
        if (Directory.Exists(fresh))
        {
            FileRetry.Run(() => Directory.Delete(fresh, recursive: true));
        }

        var completed = false;
        try
        {
            if (!TryUnpack(zipFile, fresh, progress, cancellation) || !IsInstallation(fresh))
            {
                return false;
            }

            cancellation.ThrowIfCancellationRequested();
            Swap(fresh, staging);
            completed = true;
            return true;
        }
        finally
        {
            if (!completed)
            {
                // With retries: a virus scanner may still be reading what was just extracted.
                RetiredFolder.TryDelete(fresh, log, attempts: 10);
            }
        }
    }

    /// <summary>
    /// Entry by entry, so that it can be cancelled. False for an entry that would not become exactly the file it names inside the folder,
    /// and for two entries of the same file.
    /// </summary>
    private bool TryUnpack(string zipFile, string folder, IProgress<OperationProgress>? progress, CancellationToken cancellation)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);
        using var archive = ZipFile.OpenRead(zipFile);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var done = 0;
        foreach (var entry in archive.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            // The names first: GetFullPath throws for some of them and silently changes others.
            var target = HasPlainNames(entry.FullName) ? Path.GetFullPath(Path.Combine(root, entry.FullName)) : null;
            if (target is null || !target.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                || (entry.Name.Length > 0 && !files.Add(target)))
            {
                log.Warn("The package has an entry that is not allowed: " + entry.FullName);
                return false;
            }

            progress?.Report(new OperationProgress(++done, null, entry.FullName));
            if (entry.Name.Length == 0)
            {
                Directory.CreateDirectory(target);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target);
            }
        }

        return true;
    }

    /// <summary>The last segment of a folder entry is empty.</summary>
    private static bool HasPlainNames(string entryName)
    {
        var segments = entryName.Split('/', '\\');
        var count = segments[^1].Length == 0 ? segments.Length - 1 : segments.Length;
        return segments.Take(count).All(InstallList.IsPlainName);
    }

    /// <summary>The program is there, and the top level is exactly what the list says.</summary>
    private bool IsInstallation(string folder)
    {
        var listed = InstallList.Read(folder);
        var present = Directory.EnumerateFileSystemEntries(folder).Select(entry => Path.GetFileName(entry));
        if (File.Exists(Path.Combine(folder, UpdateProduct.ExecutableName))
            && listed is not null
            && listed.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(present))
        {
            return true;
        }

        log.Warn("The package lacks the program or does not match its file list.");
        return false;
    }

    /// <summary>
    /// An old staging folder is moved out of the way as a whole and not deleted in place: with a program running from it, deleting
    /// would remove everything else and then fail.
    /// </summary>
    private void Swap(string fresh, string staging)
    {
        var parent = Path.GetDirectoryName(staging)!;
        var oldName = Path.GetFileName(staging) + ".old";
        foreach (var leftover in Directory.GetDirectories(parent, oldName + "*"))
        {
            RetiredFolder.TryDelete(leftover, log);
        }

        string? old = null;
        if (Directory.Exists(staging))
        {
            // A leftover with a running program keeps its name, so take one that is still free.
            old = Path.Combine(parent, oldName);
            for (var number = 2; Path.Exists(old); number++)
            {
                old = Path.Combine(parent, $"{oldName}-{number}");
            }

            FileRetry.Run(() => Directory.Move(staging, old));
        }

        FileRetry.Run(() => Directory.Move(fresh, staging));
        if (old is not null)
        {
            RetiredFolder.TryDelete(old, log);
        }
    }
}
