using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Marketwatch.Core.Grouping;

/// <summary>
/// Turns a marketplace title into a comparable form: lower case, no diacritics, no punctuation, and
/// without the marketplace noise that says nothing about the product ("neu", "ovp", "blitzversand").
/// <para>
/// The noise list deliberately keeps words that change what is being sold — "defekt", "konvolut",
/// "nur hülle" — because those must still separate groups later. Only wording about the transaction is
/// removed, never wording about the item.
/// </para>
/// </summary>
public static partial class TitleNormalizer
{
    /// <summary>Words describing the transaction, not the product.</summary>
    private static readonly HashSet<string> NoiseWords = new(StringComparer.Ordinal)
    {
        "neu", "neuwertig", "originalverpackt", "unbenutzt", "ungeoeffnet",
        "versand", "blitzversand", "versandkostenfrei", "kostenloser", "gratis",
        "top", "super", "guter", "gut", "sehr", "zustand", "wie",
        "sofort", "sofortkauf", "kaufen", "verkaufe", "verkauf", "biete", "angebot",
        "privatverkauf", "raritaet", "selten", "vintage", "retro",
        "aus", "der", "die", "das", "und", "oder", "mit", "ohne", "fuer", "von", "im", "in",
        "inkl", "incl", "inklusive", "set", "stueck", "stk", "pcs", "nr", "no",
        "vb", "verhandlungsbasis", "preis", "euro",
    };

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonAlphanumericRegex();

    /// <summary>Lower-cased, transliterated, punctuation-free version of the title.</summary>
    public static string Normalize(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        string transliterated = Transliterate(title.ToLowerInvariant());
        string cleaned = NonAlphanumericRegex().Replace(transliterated, " ");

        return string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Normalised title reduced to the tokens that actually identify a product.</summary>
    public static IReadOnlyList<string> Tokenize(string? title)
    {
        string normalized = Normalize(title);

        if (normalized.Length == 0)
        {
            return [];
        }

        return [.. normalized
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length > 1 && !NoiseWords.Contains(token))];
    }

    /// <summary>Normalised title with noise words removed, as a single string.</summary>
    public static string NormalizeAndStripNoise(string? title) => string.Join(' ', Tokenize(title));

    private static string Transliterate(string value)
    {
        StringBuilder builder = new(value.Length);

        foreach (char character in value)
        {
            switch (character)
            {
                case 'ä': builder.Append("ae"); break;
                case 'ö': builder.Append("oe"); break;
                case 'ü': builder.Append("ue"); break;
                case 'ß': builder.Append("ss"); break;
                case 'é' or 'è' or 'ê' or 'ë': builder.Append('e'); break;
                case 'á' or 'à' or 'â': builder.Append('a'); break;
                case 'ó' or 'ò' or 'ô': builder.Append('o'); break;
                case 'í' or 'ì' or 'î': builder.Append('i'); break;
                case 'ú' or 'ù' or 'û': builder.Append('u'); break;
                case 'ç': builder.Append('c'); break;
                case 'ñ': builder.Append('n'); break;
                default:
                    builder.Append(
                        CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark
                            ? string.Empty
                            : character);
                    break;
            }
        }

        return builder.ToString();
    }
}
