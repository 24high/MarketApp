using Marketwatch.Core.Grouping;

namespace Marketwatch.Services.Discovery;

/// <summary>Why a listing ended up in the discovery list. Shown to the user, not just used internally.</summary>
public enum DiscoveryReason
{
    /// <summary>Price sits clearly below the known distribution of its product group.</summary>
    PriceAnomaly = 0,

    /// <summary>The listing carries an identifier that matches a product we already price.</summary>
    IdentifierMatch = 1,

    /// <summary>Wording suggesting the seller does not know the value.</summary>
    SignalWords = 2,

    /// <summary>The seller lowered the price sharply.</summary>
    PriceDrop = 3,
}

public sealed record DiscoverySignal(DiscoveryReason Reason, double Weight, string Explanation);

/// <summary>Text signals in a listing. Pure functions so the wording rules can be tested.</summary>
public static class DiscoverySignals
{
    /// <summary>
    /// Finds wording that suggests an uninformed seller. On its own this means little — someone can
    /// write "Nachlass" over a correctly priced item — which is why it is a weak signal that only
    /// matters next to a price that is actually low.
    /// </summary>
    public static IReadOnlyList<string> FindSignalWords(string? text, IEnumerable<string> signalWords)
    {
        ArgumentNullException.ThrowIfNull(signalWords);

        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        string normalized = TitleNormalizer.Normalize(text);

        return [.. signalWords
            .Select(word => (Word: word, Normalized: TitleNormalizer.Normalize(word)))
            .Where(entry => entry.Normalized.Length > 0
                && normalized.Contains(entry.Normalized, StringComparison.Ordinal))
            .Select(entry => entry.Word)];
    }

    /// <summary>
    /// How far a price sits below a reference, in percent. Negative when the price is above the
    /// reference.
    /// </summary>
    public static decimal? DiscountAgainst(long priceCents, long? referenceCents)
    {
        if (referenceCents is not { } reference || reference <= 0 || priceCents <= 0)
        {
            return null;
        }

        return (reference - priceCents) * 100m / reference;
    }
}
