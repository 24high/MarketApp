using System.Globalization;
using System.Web;
using Marketwatch.Core.Adapters;

namespace Marketwatch.Adapters.Ebay;

internal static class EbayUrls
{
    public const string BaseUrl = "https://www.ebay.de";

    public static Uri Search(SearchQuery query, int page)
    {
        List<string> parameters =
        [
            "_nkw=" + HttpUtility.UrlEncode(BuildTerm(query)),
            "_sacat=0",
            "_ipg=60",
            "_pgn=" + page.ToString(CultureInfo.InvariantCulture),
        ];

        if (query.SoldOnly)
        {
            // Completed and sold listings - the only hard sold signal any German marketplace offers.
            parameters.Add("LH_Sold=1");
            parameters.Add("LH_Complete=1");
        }

        if (query.MinPriceCents is not null)
        {
            parameters.Add("_udlo=" + (query.MinPriceCents.Value / 100).ToString(CultureInfo.InvariantCulture));
        }

        if (query.MaxPriceCents is not null)
        {
            parameters.Add("_udhi=" + (query.MaxPriceCents.Value / 100).ToString(CultureInfo.InvariantCulture));
        }

        parameters.Add("_sop=" + SortCode(query.SortOrder).ToString(CultureInfo.InvariantCulture));

        return new Uri($"{BaseUrl}/sch/i.html?{string.Join('&', parameters)}");
    }

    public static Uri Listing(string externalId) => new($"{BaseUrl}/itm/{externalId}");

    /// <summary>eBay understands exclusions inside the query itself ("zelda -konvolut").</summary>
    private static string BuildTerm(SearchQuery query)
    {
        IEnumerable<string> exclusions = query.ExcludedTerms
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .Select(term => "-" + term.Trim());

        return string.Join(' ', new[] { query.Term }.Concat(exclusions));
    }

    private static int SortCode(SearchSortOrder order) => order switch
    {
        SearchSortOrder.NewlyListed => 10,
        SearchSortOrder.PriceAscending => 15,
        SearchSortOrder.EndingSoonest => 1,
        _ => 12,
    };
}
