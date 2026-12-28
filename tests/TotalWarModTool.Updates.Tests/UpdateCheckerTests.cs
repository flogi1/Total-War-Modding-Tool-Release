using System.Net;

namespace TotalWarModTool.Updates.Tests;

public class UpdateCheckerTests
{
    private const string ReleaseJson = """{"tag_name":"v0.2.0","html_url":"https://example/release"}""";

    private static Task<UpdateCheckResult> Check(FakeHttpHandler handler, AppVersion installed, CancellationToken cancellation = default) =>
        new UpdateChecker(new HttpClient(handler), "o/r").CheckAsync(installed, cancellation);

    private static FakeHttpHandler Release() => FakeHttpHandler.Answering(HttpStatusCode.OK, ReleaseJson);

    [Fact]
    public async Task A_newer_version_is_reported_as_an_update()
    {
        var handler = Release();

        var result = await Check(handler, new AppVersion(0, 1, 0));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal(UpdateCheckProblem.None, result.Problem);
        Assert.Equal("https://example/release", result.Release!.HtmlUrl);
        Assert.Equal("https://api.github.com/repos/o/r/releases/latest", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("TotalWarModTool/0.1.0", handler.LastRequest.Headers.UserAgent.ToString());
        Assert.Equal("application/vnd.github+json", handler.LastRequest.Headers.Accept.ToString());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task The_same_or_an_older_version_is_up_to_date(int installedMinor)
    {
        var result = await Check(Release(), new AppVersion(0, installedMinor, 0));

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.NotNull(result.Release);
    }

    [Fact]
    public async Task No_release_yet_is_not_an_error()
    {
        var result = await Check(FakeHttpHandler.Answering(HttpStatusCode.NotFound, "{}"), new AppVersion(0, 1, 0));

        Assert.Equal(new UpdateCheckResult(UpdateCheckStatus.UpToDate), result);
    }

    [Fact]
    public async Task A_server_error_names_the_status_code()
    {
        var result = await Check(FakeHttpHandler.Answering(HttpStatusCode.InternalServerError, ""), new AppVersion(0, 1, 0));

        Assert.Equal(new UpdateCheckResult(UpdateCheckStatus.Failed, Problem: UpdateCheckProblem.HttpStatus, Detail: "500"), result);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(IOException))]
    // A file of the local feed that may not be read.
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task A_broken_connection_is_a_network_problem(Type errorType)
    {
        var error = (Exception)Activator.CreateInstance(errorType, "offline")!;

        var result = await Check(FakeHttpHandler.Throwing(error), new AppVersion(0, 1, 0));

        Assert.Equal(new UpdateCheckResult(UpdateCheckStatus.Failed, Problem: UpdateCheckProblem.Network, Detail: "offline"), result);
    }

    [Fact]
    public async Task A_timeout_is_a_network_problem()
    {
        var result = await Check(FakeHttpHandler.Throwing(new TaskCanceledException("timeout")), new AppVersion(0, 1, 0));

        Assert.Equal(new UpdateCheckResult(UpdateCheckStatus.Failed, Problem: UpdateCheckProblem.Network, Detail: "timeout"), result);
    }

    [Fact]
    public async Task Cancelling_the_search_throws()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Check(Release(), new AppVersion(0, 1, 0), cancellation.Token));
    }

    [Fact]
    public async Task An_error_after_cancelling_is_a_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new FakeHttpHandler(_ =>
        {
            cancellation.Cancel();
            throw new IOException("aborted");
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Check(handler, new AppVersion(0, 1, 0), cancellation.Token));
    }

    [Fact]
    public async Task An_unreadable_answer_is_a_failure()
    {
        var result = await Check(FakeHttpHandler.Answering(HttpStatusCode.OK, "<html>"), new AppVersion(0, 1, 0));

        Assert.Equal(new UpdateCheckResult(UpdateCheckStatus.Failed, Problem: UpdateCheckProblem.Unreadable), result);
    }

    [Fact]
    public async Task A_wrong_charset_does_not_throw()
    {
        var handler = FakeHttpHandler.Answering(HttpStatusCode.OK, System.Text.Encoding.UTF8.GetBytes(ReleaseJson), "application/json; charset=nonsense");

        var result = await Check(handler, new AppVersion(0, 1, 0));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
    }
}

public class UpdateScheduleTests
{
    [Fact]
    public void Due_without_a_last_check_after_24_hours_and_after_a_jump_of_the_clock()
    {
        var now = new DateTimeOffset(2026, 9, 19, 12, 0, 0, TimeSpan.Zero);

        Assert.True(UpdateSchedule.IsDue(null, now));
        Assert.True(UpdateSchedule.IsDue(now.AddHours(-24), now));
        Assert.False(UpdateSchedule.IsDue(now.AddHours(-23), now));
        Assert.True(UpdateSchedule.IsDue(now.AddHours(2), now));
    }

    [Theory]
    [InlineData("1.2.0", true)]
    [InlineData("1.3.0", true)]
    [InlineData("1.1.0", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("x", false)]
    public void A_skipped_version_covers_itself_and_older_ones(string? skipped, bool expected) =>
        Assert.Equal(expected, UpdateSchedule.IsSkipped(new AppVersion(1, 2, 0), skipped));
}

public class LocalFeedHandlerTests
{
    [Fact]
    public async Task The_feed_serves_only_files_of_its_folder()
    {
        using var temp = new TempDir();
        var folder = temp.File("feed");
        Directory.CreateDirectory(folder);
        File.WriteAllText(temp.File("secret.txt"), "secret");
        File.WriteAllText(Path.Combine(folder, "a package.zip"), "hallo");
        LocalFeed.Write(folder, new AppVersion(0, 2, 0));
        using var client = new HttpClient(new LocalFeedHandler(folder));

        var search = await new UpdateChecker(client, "o/r").CheckAsync(new AppVersion(0, 1, 0), CancellationToken.None);
        var asset = search.Release!.FindAsset("a package.zip")!;

        Assert.Equal("hallo", await client.GetStringAsync(asset.DownloadUrl));
        foreach (var url in (string[])[LocalFeed.BaseUrl + "..%5Csecret.txt", LocalFeed.BaseUrl + "missing.zip", "https://github.com/o/r/a%20package.zip"])
        {
            using var response = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
