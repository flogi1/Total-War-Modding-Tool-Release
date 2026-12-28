using System.Net.Http.Headers;
using System.Security.Cryptography;
using TotalWarModTool.Operations;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Updates;

public enum DownloadResult { Ok, SizeMismatch, HashMismatch }

/// <summary>
/// Downloads release files. Large files are streamed and hashed while they are written; a file appears as <c>.part</c> first and gets its
/// name only when size and hash match. Network trouble of every kind is an <see cref="HttpRequestException"/>, trouble with the disk an
/// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.
/// </summary>
/// <param name="stallTimeout">How long one read may deliver nothing (60 s). The time until the headers is the client's own limit.</param>
/// <param name="time">The clock of the stall limit; the system clock if left out.</param>
public sealed class UpdateDownloader(HttpClient client, AppVersion installed, TimeSpan? stallTimeout = null, TimeProvider? time = null)
{
    private const int ReportEveryBytes = 256 * 1024;

    private readonly TimeSpan _stallTimeout = stallTimeout ?? TimeSpan.FromSeconds(60);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>A small file (manifest, signature) as a whole; null if it is larger than <paramref name="maxBytes"/>.</summary>
    public async Task<byte[]?> GetSmallAsync(string url, int maxBytes, CancellationToken cancellation)
    {
        using var response = await SendAsync(url, cancellation).ConfigureAwait(false);
        using var source = await OpenBodyAsync(response, cancellation).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await ReadAsync(source, chunk, cancellation).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>Does nothing if the right file is already there. Progress: Done and Total in bytes, Item is the file name.</summary>
    public async Task<DownloadResult> DownloadFileAsync(string url, string targetFile, long expectedSize, string expectedSha256,
        IProgress<OperationProgress>? progress, CancellationToken cancellation)
    {
        var name = Path.GetFileName(targetFile);
        if (IsComplete(targetFile, expectedSize, expectedSha256))
        {
            progress?.Report(new OperationProgress(expectedSize, expectedSize, name));
            return DownloadResult.Ok;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);
        var partFile = targetFile + ".part";
        var completed = false;
        try
        {
            var result = await DownloadToPartAsync(url, partFile, name, expectedSize, expectedSha256, progress, cancellation)
                .ConfigureAwait(false);
            if (result == DownloadResult.Ok)
            {
                AtomicFile.Replace(partFile, targetFile);
                completed = true;
            }

            return result;
        }
        finally
        {
            if (!completed)
            {
                TryDelete(partFile);
                TryDelete(targetFile);
            }
        }
    }

    private async Task<DownloadResult> DownloadToPartAsync(string url, string partFile, string name, long expectedSize,
        string expectedSha256, IProgress<OperationProgress>? progress, CancellationToken cancellation)
    {
        using var response = await SendAsync(url, cancellation).ConfigureAwait(false);
        using var source = await OpenBodyAsync(response, cancellation).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long done = 0;
        long lastReport = 0;
        using (var target = new FileStream(partFile, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await ReadAsync(source, buffer, cancellation).ConfigureAwait(false)) > 0)
            {
                done += read;
                if (done > expectedSize)
                {
                    return DownloadResult.SizeMismatch;
                }

                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
                if (done - lastReport >= ReportEveryBytes)
                {
                    lastReport = done;
                    progress?.Report(new OperationProgress(done, expectedSize, name));
                }
            }

            // Here and not in Dispose, so that a full disk is reported.
            await target.FlushAsync(cancellation).ConfigureAwait(false);
        }

        progress?.Report(new OperationProgress(done, expectedSize, name));
        if (done != expectedSize)
        {
            return DownloadResult.SizeMismatch;
        }

        return Convert.ToHexString(hash.GetHashAndReset()).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase)
            ? DownloadResult.Ok
            : DownloadResult.HashMismatch;
    }

    private Task<HttpResponseMessage> SendAsync(string url, CancellationToken cancellation) => FromNetworkAsync(async () =>
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("TotalWarModTool", installed.ToString()));
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        try
        {
            response.EnsureSuccessStatusCode();
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }, cancellation);

    private static Task<Stream> OpenBodyAsync(HttpResponseMessage response, CancellationToken cancellation) =>
        FromNetworkAsync(() => response.Content.ReadAsStreamAsync(cancellation), cancellation);

    /// <summary>One read with its own stall limit, so that the time spent writing does not count.</summary>
    private Task<int> ReadAsync(Stream source, byte[] buffer, CancellationToken cancellation) => FromNetworkAsync(async () =>
    {
        using var stall = new CancellationTokenSource(_stallTimeout, _time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellation, stall.Token);
        return await source.ReadAsync(buffer.AsMemory(), either.Token).ConfigureAwait(false);
    }, cancellation);

    /// <summary>
    /// Runs an operation on the network side and turns every failure of it into an <see cref="HttpRequestException"/>: a broken connection
    /// is an IOException, a file of the local feed may be refused, and a cancellation the caller did not ask for is a timeout or a stall.
    /// Nothing that touches the target file belongs in here.
    /// </summary>
    private static async Task<T> FromNetworkAsync<T>(Func<Task<T>> operation, CancellationToken cancellation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
            throw new HttpRequestException(ex is OperationCanceledException ? "The server did not answer in time." : ex.Message, ex);
        }
    }

    private static bool IsComplete(string file, long size, string sha256)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length != size)
        {
            return false;
        }

        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cleanup is best effort; the original error is the one that matters.
        }
    }
}
