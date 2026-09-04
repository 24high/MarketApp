using System.Globalization;
using System.Text;
using Marketwatch.Core.Adapters;

namespace Marketwatch.Adapters.Kleinanzeigen;

/// <summary>
/// Builds the search and detail URLs. Kleinanzeigen encodes filters as path segments
/// (<c>/s-preis:10:50/seite:2/nintendo/k0</c>) rather than query parameters.
/// </summary>
internal static class KleinanzeigenUrls
{
    public const string BaseUrl = "https://www.kleinanzeigen.de";

    public static Uri Search(SearchQuery query, int page)
    {
        List<string> filters = [];

        if (query.MinPriceCents is not null || query.MaxPriceCents is not null)
        {
            string min = query.MinPriceCents is null
                ? string.Empty
                : (query.MinPriceCents.Value / 100).ToString(CultureInfo.InvariantCulture);
            string max = query.MaxPriceCents is null
                ? string.Empty
                : (query.MaxPriceCents.Value / 100).ToString(CultureInfo.InvariantCulture);

            filters.Add($"preis:{min}:{max}");
        }

        if (page > 1)
        {
            filters.Add($"seite:{page.ToString(CultureInfo.InvariantCulture)}");
        }

        string slug = Slugify(query.Term);
        string path = filters.Count == 0
            ? $"/s-{slug}/k0"
            : $"/s-{string.Join('/', filters)}/{slug}/k0";

        return new Uri(BaseUrl + path);
    }

    public static Uri Listing(string externalId) =>
        new($"{BaseUrl}/s-anzeige/marketwatch/{externalId}");

    /// <summary>Turns a search term into the URL slug the site expects: lower case, ASCII, dashes.</summary>
    public static string Slugify(string term)
    {
        StringBuilder builder = new(term.Length);

        foreach (char character in term.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else if (character is ' ' or '-' or '_' or '/')
            {
                if (builder.Length > 0 && builder[^1] != '-')
                {
                    builder.Append('-');
                }
            }
            else
            {
                string replacement = character switch
                {
                    'ä' => "ae",
                    'ö' => "oe",
                    'ü' => "ue",
                    'ß' => "ss",
                    'é' or 'è' or 'ê' => "e",
                    'á' or 'à' or 'â' => "a",
                    'ó' or 'ò' or 'ô' => "o",
                    _ => string.Empty,
                };

                builder.Append(replacement);
            }
        }

        return builder.ToString().Trim('-');
    }
}
