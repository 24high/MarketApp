namespace Marketwatch.Adapters.Http;

public static class HttpClientNames
{
    /// <summary>Named client every marketplace request goes through; carries the resilience pipeline.</summary>
    public const string Marketplace = "marketwatch.marketplace";
}
