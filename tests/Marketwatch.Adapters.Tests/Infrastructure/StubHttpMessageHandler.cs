using System.Net;

namespace Marketwatch.Adapters.Tests.Infrastructure;

/// <summary>
/// Serves recorded responses and fails loudly on anything it does not know. That failure is the point:
/// it guarantees no test can quietly reach a real marketplace.
/// </summary>
internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly List<(Func<Uri, bool> Matches, Func<HttpResponseMessage> Respond)> _routes = [];

    public List<Uri> RequestedUris { get; } = [];

    public StubHttpMessageHandler Respond(string uriContains, string content, HttpStatusCode status = HttpStatusCode.OK)
    {
        _routes.Add((
            uri => uri.ToString().Contains(uriContains, StringComparison.OrdinalIgnoreCase),
            () => new HttpResponseMessage(status) { Content = new StringContent(content) }));

        return this;
    }

    public StubHttpMessageHandler RespondWithStatus(string uriContains, HttpStatusCode status)
    {
        _routes.Add((
            uri => uri.ToString().Contains(uriContains, StringComparison.OrdinalIgnoreCase),
            () => new HttpResponseMessage(status) { Content = new StringContent(string.Empty) }));

        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Uri uri = request.RequestUri
            ?? throw new InvalidOperationException("Request without a URI.");

        RequestedUris.Add(uri);

        foreach ((Func<Uri, bool> matches, Func<HttpResponseMessage> respond) in _routes)
        {
            if (matches(uri))
            {
                return Task.FromResult(respond());
            }
        }

        throw new InvalidOperationException(
            $"Unexpected request to {uri}. Adapter tests must run entirely against fixtures.");
    }
}
