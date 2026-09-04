namespace Marketwatch.Adapters.Tests.Infrastructure;

internal sealed class StubHttpClientFactory(StubHttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}
