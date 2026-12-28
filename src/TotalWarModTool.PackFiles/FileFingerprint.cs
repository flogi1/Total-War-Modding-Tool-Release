using System.Security.Cryptography;

namespace TotalWarModTool.PackFiles;

/// <summary>
/// Identity of a file's state: path, size and last write time, and for project files also a hash of the content. A cache is stale when any of
/// them changes. Record equality includes <paramref name="ContentHash"/>: a fingerprint with a hash never equals one without.
/// </summary>
/// <param name="ContentHash">SHA-256 of the file's bytes as upper-case hex; null for a fingerprint that was read without it (packs).</param>
public sealed record FileFingerprint(string Path, long Length, DateTime LastWriteTimeUtc, string? ContentHash = null)
{
    private const int HashAttempts = 4;

    /// <summary>Returns null when the file is missing or not accessible.</summary>
    public static FileFingerprint? TryRead(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new FileFingerprint(path, info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Like <see cref="TryRead"/>, with the content hash. Length and time are read before the file is hashed, so a change in between shows up
    /// as a mismatch later. Returns null when the file is missing, cannot be opened for reading (locked exclusively, access denied) or fails
    /// while it is read.
    /// </summary>
    public static FileFingerprint? TryReadWithHash(string path)
    {
        // Like AtomicFile.MoveWithRetry (Storage, which PackFiles must not reference): another process (virus scanner, sync client) may hold the
        // file without read sharing for a few milliseconds right after a write. 4 attempts with pauses of 25, 50 and 75 ms (150 ms in all) leave a
        // wide margin; a lock that lasts longer is given up on (null). Only a lock is retried: a missing file, access denied, a path that is too
        // long or any other IO error gives null at once, because waiting does not change them.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    return null;
                }

                var length = info.Length;
                var time = info.LastWriteTimeUtc;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return new FileFingerprint(path, length, time, Convert.ToHexString(SHA256.HashData(stream)));
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (IOException ex) when (IsLock(ex))
            {
                if (attempt == HashAttempts)
                {
                    return null;
                }

                Thread.Sleep(25 * attempt);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    // ERROR_SHARING_VIOLATION (32) or ERROR_LOCK_VIOLATION (33) in the low word of the HResult: another process holds the file.
    private static bool IsLock(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;
}
