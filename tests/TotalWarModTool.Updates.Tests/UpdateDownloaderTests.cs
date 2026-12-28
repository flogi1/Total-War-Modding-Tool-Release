using System.Net;
using System.Security.Cryptography;
using System.Text;
using TotalWarModTool.Operations;

namespace TotalWarModTool.Updates.Tests;

public class UpdateDownloaderTests
{
    private const string Url = "https://github.com/x";

    private static readonly AppVersion Installed = new(1, 0, 0);
    private static readonly byte[] Body = Enumerable.Range(0, 600_000).Select(i => (byte)(i % 251)).ToArray();
    private static readonly string BodyHash = Convert.ToHexString(SHA256.HashData(Body)).ToLowerInvariant();

    [Fact]
    public async Task A_download_writes_the_file_and_reports_progress()
    {
        using var temp = new TempDir();
        var target = Path.Combine(temp.Path, "download", "package.zip");
        var reports = new List<OperationProgress>();
        var handler = Serving(Body);

        var result = await Downloader(handler).DownloadFileAsync(
            Url, target, Body.Length, BodyHash, new SyncProgress(reports), CancellationToken.None);

        Assert.Equal(DownloadResult.Ok, result);
        Assert.Equal(Body, File.ReadAllBytes(target));
        Assert.False(File.Exists(target + ".part"));
        Assert.True(reports.Count >= 2);
        Assert.Equal(new OperationProgress(Body.Length, Body.Length, "package.zip"), reports[^1]);
        Assert.Equal("TotalWarModTool/1.0.0", handler.LastRequest!.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task A_wrong_hash_or_size_is_detected_and_nothing_stays_behind()
    {
        using var temp = new TempDir();
        var target = temp.File("package.zip");
        var downloader = Downloader(Serving(Body));

        Task<DownloadResult> Download(long size, string hash) =>
            downloader.DownloadFileAsync(Url, target, size, hash, null, CancellationToken.None);

        Assert.Equal(DownloadResult.HashMismatch, await Download(Body.Length, new string('0', 64)));
        Assert.Equal(DownloadResult.SizeMismatch, await Download(Body.Length - 1, BodyHash));
        Assert.Equal(DownloadResult.SizeMismatch, await Download(Body.Length + 1, BodyHash));
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ".part"));
    }

    [Fact]
    public async Task A_correct_file_that_is_already_there_is_not_downloaded_again()
    {
        using var temp = new TempDir();
        var target = temp.File("package.zip");
        File.WriteAllBytes(target, Body);
        var handler = Serving(Body);
        var reports = new List<OperationProgress>();

        var result = await Downloader(handler).DownloadFileAsync(
            Url, target, Body.Length, BodyHash, new SyncProgress(reports), CancellationToken.None);

        Assert.Equal(DownloadResult.Ok, result);
        Assert.Null(handler.LastRequest);
        Assert.Equal([new OperationProgress(Body.Length, Body.Length, "package.zip")], reports);
    }

    [Fact]
    public async Task A_wrong_file_that_is_already_there_is_downloaded_again()
    {
        using var temp = new TempDir();
        var target = temp.File("package.zip");
        var broken = (byte[])Body.Clone();
        broken[100] ^= 0xFF;
        File.WriteAllBytes(target, broken);
        var handler = Serving(Body);

        var result = await Downloader(handler).DownloadFileAsync(Url, target, Body.Length, BodyHash, null, CancellationToken.None);

        Assert.Equal(DownloadResult.Ok, result);
        Assert.NotNull(handler.LastRequest);
        Assert.Equal(Body, File.ReadAllBytes(target));
    }

    [Fact]
    public async Task A_cancelled_download_throws_and_cleans_up()
    {
        using var temp = new TempDir();
        var target = temp.File("package.zip");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Downloader(Serving(Body)).DownloadFileAsync(Url, target, Body.Length, BodyHash, null, cancellation.Token));
        Assert.False(File.Exists(target + ".part"));
    }

    [Fact]
    public async Task Cancelling_while_the_body_arrives_is_a_cancellation_not_a_network_problem()
    {
        using var temp = new TempDir();
        var target = temp.File("package.zip");
        using var cancellation = new CancellationTokenSource();
        var downloader = Downloader(Streaming(new FakeStream(async (call, token) =>
        {
            if (call == 0)
            {
                return 3;
            }

            cancellation.Cancel();
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        })));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            downloader.DownloadFileAsync(Url, target, 10, BodyHash, null, cancellation.Token));
        Assert.False(File.Exists(target + ".part"));
    }

    [Fact]
    public async Task A_small_file_that_is_too_large_is_refused()
    {
        var downloader = Downloader(Serving(Encoding.UTF8.GetBytes("12345")));

        Assert.Equal("12345", Encoding.UTF8.GetString((await downloader.GetSmallAsync(Url, 5, CancellationToken.None))!));
        Assert.Null(await downloader.GetSmallAsync(Url, 4, CancellationToken.None));
    }

    [Fact]
    public async Task An_error_status_is_a_network_problem()
    {
        var downloader = Downloader(FakeHttpHandler.Answering(HttpStatusCode.NotFound, ""));

        await Assert.ThrowsAsync<HttpRequestException>(() => downloader.GetSmallAsync(Url, 100, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stalled_download_ends_as_a_network_problem(bool toFile)
    {
        using var temp = new TempDir();
        var target = temp.File("package.zip");
        var time = new ManualTime();
        var downloader = Downloader(
            Streaming(new FakeStream((call, token) =>
            {
                if (call > 0)
                {
                    time.Advance(TimeSpan.FromSeconds(61));
                    token.ThrowIfCancellationRequested();
                }

                return Task.FromResult(call == 0 ? 3 : 0);
            })),
            TimeSpan.FromSeconds(60),
            time);

        Task download = toFile
            ? downloader.DownloadFileAsync(Url, target, 10, BodyHash, null, CancellationToken.None)
            : downloader.GetSmallAsync(Url, 100, CancellationToken.None);

        await Assert.ThrowsAsync<HttpRequestException>(() => download);
        Assert.False(File.Exists(target + ".part"));
    }

    [Theory]
    // Eight reads take 320 s together, but each one stays below the limit of 60 s.
    [InlineData(40, true)]
    [InlineData(61, false)]
    public async Task The_stall_limit_counts_for_each_read_alone(int secondsPerRead, bool arrives)
    {
        var time = new ManualTime();
        var downloader = Downloader(
            Streaming(new FakeStream((call, token) =>
            {
                time.Advance(TimeSpan.FromSeconds(secondsPerRead));
                token.ThrowIfCancellationRequested();
                return Task.FromResult(call < 8 ? 1 : 0);
            })),
            TimeSpan.FromSeconds(60),
            time);

        var download = downloader.GetSmallAsync(Url, 100, CancellationToken.None);

        if (arrives)
        {
            Assert.Equal(8, (await download)!.Length);
        }
        else
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => download);
        }
    }

    [Fact]
    public async Task Cancelling_during_a_read_is_a_cancellation_not_a_network_problem()
    {
        using var cancellation = new CancellationTokenSource();
        var downloader = Downloader(
            Streaming(new FakeStream((_, token) =>
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.FromResult(0);
            })),
            TimeSpan.FromSeconds(60),
            new ManualTime());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloader.GetSmallAsync(Url, 100, cancellation.Token));
    }

    [Fact]
    public async Task A_timeout_before_the_headers_is_a_network_problem()
    {
        var timedOut = Downloader(FakeHttpHandler.Throwing(new TaskCanceledException()));
        await Assert.ThrowsAsync<HttpRequestException>(() => timedOut.GetSmallAsync(Url, 100, CancellationToken.None));

        using var cancellation = new CancellationTokenSource();
        var cancelled = Downloader(new FakeHttpHandler(_ =>
        {
            cancellation.Cancel();
            throw new TaskCanceledException();
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.GetSmallAsync(Url, 100, cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_broken_connection_is_a_network_problem_not_a_disk_problem(bool toFile)
    {
        using var temp = new TempDir();
        var target = temp.File("package.zip");
        var downloader = Downloader(Streaming(new FakeStream((call, _) =>
            call == 0 ? Task.FromResult(3) : throw new HttpIOException(HttpRequestError.ResponseEnded))));

        Task download = toFile
            ? downloader.DownloadFileAsync(Url, target, 10, BodyHash, null, CancellationToken.None)
            : downloader.GetSmallAsync(Url, 100, CancellationToken.None);

        await Assert.ThrowsAsync<HttpRequestException>(() => download);
        Assert.False(File.Exists(target + ".part"));
    }

    [Fact]
    public async Task A_target_that_cannot_be_written_is_a_disk_problem()
    {
        using var temp = new TempDir();
        var target = temp.File("package.zip");
        Directory.CreateDirectory(target + ".part");

        var error = await Record.ExceptionAsync(() =>
            Downloader(Serving(Body)).DownloadFileAsync(Url, target, Body.Length, BodyHash, null, CancellationToken.None));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
    }

    private static UpdateDownloader Downloader(HttpMessageHandler handler, TimeSpan? stallTimeout = null, TimeProvider? time = null) =>
        new(new HttpClient(handler), Installed, stallTimeout, time);

    private static FakeHttpHandler Serving(byte[] body) => FakeHttpHandler.Answering(HttpStatusCode.OK, body);

    private static FakeHttpHandler Streaming(Stream body) =>
        new(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });

    private sealed class SyncProgress(List<OperationProgress> reports) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => reports.Add(value);
    }

    /// <summary>A body whose reads do what the test says: the argument is the number of the read, the result the bytes delivered.</summary>
    private sealed class FakeStream(Func<int, CancellationToken, Task<int>> read) : Stream
    {
        private int _calls;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await read(_calls++, cancellationToken);
            buffer.Span[..count].Clear();
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
