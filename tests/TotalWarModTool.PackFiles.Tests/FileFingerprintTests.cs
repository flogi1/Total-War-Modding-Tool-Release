using System.Diagnostics;
using Xunit.Abstractions;

namespace TotalWarModTool.PackFiles.Tests;

public class FileFingerprintTests(ITestOutputHelper output)
{
    [Fact]
    public void Two_contents_of_equal_length_and_time_differ_by_hash()
    {
        using var dir = new TempDir();
        var path = dir.File("a.tsv");
        var time = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.WriteAllText(path, "aaaa");
        File.SetLastWriteTimeUtc(path, time);
        var first = FileFingerprint.TryReadWithHash(path);
        File.WriteAllText(path, "bbbb");
        File.SetLastWriteTimeUtc(path, time);
        var second = FileFingerprint.TryReadWithHash(path);

        Assert.Equal((first!.Length, first.LastWriteTimeUtc), (second!.Length, second.LastWriteTimeUtc));
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void A_fingerprint_with_a_hash_never_equals_one_without()
    {
        using var dir = new TempDir();
        var path = dir.File("a.tsv");
        File.WriteAllText(path, "aaaa");

        var plain = FileFingerprint.TryRead(path);
        var hashed = FileFingerprint.TryReadWithHash(path);

        Assert.Null(plain!.ContentHash);
        Assert.Equal(64, hashed!.ContentHash!.Length);
        Assert.Equal(hashed.ContentHash, hashed.ContentHash!.ToUpperInvariant());
        Assert.NotEqual(plain, hashed);
    }

    [Fact]
    public void A_missing_file_gives_null()
    {
        using var dir = new TempDir();

        Assert.Null(FileFingerprint.TryReadWithHash(dir.File("missing.tsv")));
    }

    [Fact]
    public void A_file_that_cannot_be_read_gives_null()
    {
        using var dir = new TempDir();
        var path = dir.File("a.tsv");
        File.WriteAllText(path, "aaaa");
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Null(FileFingerprint.TryReadWithHash(path));
    }

    [Fact]
    public async Task A_file_that_is_locked_only_briefly_is_hashed_after_the_retry()
    {
        using var dir = new TempDir();
        var path = dir.File("a.tsv");
        File.WriteAllText(path, "aaaa");
        var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Run(() =>
        {
            Thread.Sleep(15);
            held.Dispose();
        });

        var fingerprint = FileFingerprint.TryReadWithHash(path);
        await release;

        Assert.False(string.IsNullOrEmpty(fingerprint?.ContentHash));
    }

    [Fact]
    public void A_file_without_read_access_gives_null_at_once_without_the_lock_retries()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        var path = dir.File("a.tsv");
        File.WriteAllText(path, "aaaa");

        // Deny reading the content to the current user (the owner keeps the right to change the ACL, so no admin rights are needed). The
        // attributes stay readable, so the file exists for FileInfo and only the open is refused: access denied, which no retry can change.
        var info = new FileInfo(path);
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var deny = new System.Security.AccessControl.FileSystemAccessRule(user, System.Security.AccessControl.FileSystemRights.ReadData,
            System.Security.AccessControl.AccessControlType.Deny);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(deny);
        info.SetAccessControl(acl);
        try
        {
            // The retries for a lock sleep 150 ms in all; a refusal that is no lock must not wait for them. A busy machine can only make a
            // pass slower, so one pass below the limit is enough.
            var limit = TimeSpan.FromMilliseconds(150);
            var times = new List<TimeSpan>();
            while (times.Count < 10 && (times.Count == 0 || times[^1] >= limit))
            {
                var watch = Stopwatch.StartNew();
                var fingerprint = FileFingerprint.TryReadWithHash(path);
                times.Add(watch.Elapsed);
                Assert.Null(fingerprint);
            }

            var all = string.Join(", ", times.Select(t => t.TotalMilliseconds.ToString("F1")));
            Assert.True(times.Min() < limit, $"no pass below {limit.TotalMilliseconds:F0} ms (all: {all})");
        }
        finally
        {
            acl = info.GetAccessControl();
            acl.RemoveAccessRule(deny);
            info.SetAccessControl(acl);
        }
    }

    [Fact]
    public void A_file_that_is_open_for_writing_by_others_is_still_hashed()
    {
        using var dir = new TempDir();
        var path = dir.File("a.tsv");
        File.WriteAllText(path, "aaaa");
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

        Assert.NotNull(FileFingerprint.TryReadWithHash(path)?.ContentHash);
    }

    [Fact]
    public void Hashing_a_10_mb_file_is_fast_enough()
    {
        using var dir = new TempDir();
        var path = dir.File("big.tsv");
        var bytes = new byte[10 * 1024 * 1024];
        new Random(1).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        FileFingerprint.TryReadWithHash(path);   // warm up

        // A busy machine can only make a pass slower, so one pass below the limit shows that the hash is fast enough.
        var limit = TimeSpan.FromMilliseconds(50);
        var times = new List<TimeSpan>();
        while (times.Count < 10 && (times.Count == 0 || times[^1] >= limit))
        {
            var watch = Stopwatch.StartNew();
            FileFingerprint.TryReadWithHash(path);
            times.Add(watch.Elapsed);
        }

        var all = string.Join(", ", times.Select(t => t.TotalMilliseconds.ToString("F1")));
        output.WriteLine($"hashes of 10 MiB in ms: {all}");
        Assert.True(times.Min() < limit, $"no pass below {limit.TotalMilliseconds:F0} ms (all: {all})");
    }
}
