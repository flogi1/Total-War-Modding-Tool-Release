using System.Net;
using System.Text;

namespace TotalWarModTool.Updates.Tests;

/// <summary>Answers requests without any network. The answer may throw to fake a broken connection or a timeout.</summary>
internal sealed class FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public HttpRequestMessage? LastRequest { get; private set; }

    public static FakeHttpHandler Answering(HttpStatusCode status, byte[] body, string contentType = "application/json") => new(_ =>
    {
        var content = new ByteArrayContent(body);
        content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        return new HttpResponseMessage(status) { Content = content };
    });

    public static FakeHttpHandler Answering(HttpStatusCode status, string body) => Answering(status, Encoding.UTF8.GetBytes(body));

    public static FakeHttpHandler Throwing(Exception exception) => new(_ => throw exception);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LastRequest = request;
        return Task.FromResult(answer(request));
    }
}
