using System.Security.Cryptography;
using System.Text;

namespace TotalWarModTool.Updates;

/// <summary>Everything one installation keeps for its updates. Two program folders never share anything.</summary>
public sealed class UpdatePaths(string root, string installFolder)
{
    public const string BackupFolderName = ".update-backup";
    public const string FailedFolderName = ".update-failed";

    /// <summary>In the backup while it may be the only copy of the old version.</summary>
    public const string IncompleteMarkerName = ".incomplete";

    /// <summary>Full path without a trailing separator; the root of a drive keeps it.</summary>
    public string InstallFolder { get; } = Normalize(installFolder);

    /// <summary>
    /// <c>root\&lt;identifier&gt;</c>, the identifier being computed from the program folder (upper and lower case do not count). The old and
    /// the new version must find the same place, so this is part of the contract between the versions.
    /// </summary>
    public string OwnFolder { get; } = Path.Combine(root, Identifier(Normalize(installFolder)));

    public string LockFile => Path.Combine(OwnFolder, "update.lock");

    public string BackupFolder => Path.Combine(InstallFolder, BackupFolderName);

    public string IncompleteMarker => Path.Combine(BackupFolder, IncompleteMarkerName);

    /// <summary>
    /// Whether the backup may be the only copy of the old version: it carries the marker and holds something else too. With the marker
    /// alone, nothing had been moved yet or everything had come back. A folder that cannot be read counts as incomplete.
    /// <para>
    /// After <see cref="ApplyOutcome.RollbackFailed"/> it tells the two cases apart. True: parts of the old version are only in the backup.
    /// False: the new version is complete in place. The rare exceptions are listed there.
    /// </para>
    /// </summary>
    public bool HasIncompleteBackup()
    {
        if (!Directory.Exists(BackupFolder))
        {
            return false;
        }

        try
        {
            var entries = Directory.GetFileSystemEntries(BackupFolder);
            return entries.Length > 1 && entries.Any(entry => Path.GetFileName(entry) == IncompleteMarkerName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    public string FailedFolder => Path.Combine(InstallFolder, FailedFolderName);

    public string VersionFolder(AppVersion version) => Path.Combine(OwnFolder, version.ToString());

    public string DownloadFolder(AppVersion version) => Path.Combine(VersionFolder(version), "download");

    /// <summary>Complete or missing, never half filled.</summary>
    public string StagingFolder(AppVersion version) => Path.Combine(VersionFolder(version), "staging");

    /// <summary>The start signal: the new version writes it as soon as its main window is up.</summary>
    public string StartMarker(AppVersion version) => Path.Combine(VersionFolder(version), "started.marker");

    /// <summary>Written by the old version right before it starts the updater.</summary>
    public string AttemptFile(AppVersion version) => Path.Combine(VersionFolder(version), "attempt.marker");

    private static string Normalize(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static string Identifier(string folder) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..16].ToLowerInvariant();
}
