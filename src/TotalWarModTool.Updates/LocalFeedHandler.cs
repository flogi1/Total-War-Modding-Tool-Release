using System.Net;

namespace TotalWarModTool.Updates;

/// <summary>
/// Answers the HTTP requests of an update from a local folder written by <see cref="LocalFeed"/>: <c>…/releases/latest</c> gives the
/// release description, addresses below <see cref="LocalFeed.BaseUrl"/> give the file of that name. Only for tests and debug builds.
/// Since the addresses stay real github.com addresses, every check runs unchanged.
/// </summary>
public sealed class LocalFeedHandler(string folder) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = request.RequestUri!;
        string? file = null;
        if (uri.Host == "api.github.com" && uri.AbsolutePath.EndsWith("/releases/latest", StringComparison.Ordinal))
        {
            file = Path.Combine(folder, LocalFeed.ReleaseFile);
        }
        else if (uri.AbsoluteUri.StartsWith(LocalFeed.BaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            var name = Uri.UnescapeDataString(uri.AbsoluteUri[LocalFeed.BaseUrl.Length..]);
            if (name == Path.GetFileName(name))
            {
                file = Path.Combine(folder, name);
            }
        }

        if (file is null || !File.Exists(file))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(File.OpenRead(file)),
            RequestMessage = request,
        });
    }
}
