using System.Net.Http;
using TotalWarModTool.Updates;

namespace TotalWarModTool.App;

/// <summary>The two HTTP clients of the self-update. Both follow redirects: GitHub redirects every download.</summary>
internal sealed class UpdateClients : IDisposable
{
    private const int MaxSearchAnswerBytes = 1024 * 1024;

    private UpdateClients(HttpClient search, HttpClient download, bool allowTestPackages)
    {
        Search = search;
        Download = download;
        AllowTestPackages = allowTestPackages;
    }

    /// <summary>Reads the whole answer into memory, hence the small limit.</summary>
    public HttpClient Search { get; }

    /// <summary>The timeout only covers the time until the headers; the downloader watches the body itself.</summary>
    public HttpClient Download { get; }

    /// <summary>Only with a feed.</summary>
    public bool AllowTestPackages { get; }

    /// <summary><paramref name="feedFolder"/> is the local test feed; a release build ignores it.</summary>
    public static UpdateClients Create(string? feedFolder)
    {
#if DEBUG
        var feed = string.IsNullOrWhiteSpace(feedFolder) ? null : feedFolder;
#else
        string? feed = null;
#endif
        HttpClient Client(TimeSpan timeout) =>
            new(feed is null ? new HttpClientHandler() : new LocalFeedHandler(feed)) { Timeout = timeout };

        var search = Client(TimeSpan.FromSeconds(10));
        search.MaxResponseContentBufferSize = MaxSearchAnswerBytes;
        return new UpdateClients(search, Client(TimeSpan.FromSeconds(30)), feed is not null);
    }

    public void Dispose()
    {
        Search.Dispose();
        Download.Dispose();
    }
}
