namespace Marketwatch.Core.Grouping;

/// <summary>
/// Similarity between two listing titles: character trigrams for the wording, plus agreement of the
/// extracted attributes.
/// <para>
/// A conflicting platform forces similarity to zero. That is not a weighting choice but a hard fact:
/// the same game for N64 and for Switch are different products with different prices, however similar
/// their titles read.
/// </para>
/// </summary>
public static class TitleSimilarity
{
    public static double Compute(
        string normalizedLeft,
        ExtractedEntities left,
        string normalizedRight,
        ExtractedEntities right,
        IReadOnlyDictionary<string, double>? tokenWeights = null)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        if (Conflicts(left.Platform, right.Platform)
            || Conflicts(left.Franchise, right.Franchise)
            || left.IsAccessory != right.IsAccessory
            || left.IsBundle != right.IsBundle)
        {
            return 0;
        }

        double textual = TrigramDice(normalizedLeft, normalizedRight);
        double tokens = TokenOverlap(left.Tokens, right.Tokens, tokenWeights);
        double attributes = AttributeAgreement(left, right);

        // The token overlap carries the most weight because it is the only component that can be told
        // what matters: with inverse document frequency, "odyssey" outweighs "nintendo" and "switch",
        // which appear in nearly every hit of the watch and therefore identify nothing.
        return (0.25 * textual) + (0.55 * tokens) + (0.20 * attributes);
    }

    /// <summary>Dice coefficient over character trigrams; robust against word order and small typos.</summary>
    public static double TrigramDice(string left, string right)
    {
        HashSet<string> leftGrams = Trigrams(left);
        HashSet<string> rightGrams = Trigrams(right);

        if (leftGrams.Count == 0 || rightGrams.Count == 0)
        {
            return leftGrams.Count == rightGrams.Count ? 1 : 0;
        }

        int shared = leftGrams.Count(gram => rightGrams.Contains(gram));
        return 2.0 * shared / (leftGrams.Count + rightGrams.Count);
    }

    /// <summary>
    /// Overlap of the identifying tokens. With <paramref name="tokenWeights"/> (inverse document
    /// frequency over the whole watch) common words count for little and rare ones decide — without it
    /// "Super Mario Odyssey Nintendo Switch" and "Mario Kart 8 Deluxe Nintendo Switch" look almost
    /// identical, because three of their four words are the same.
    /// </summary>
    public static double TokenOverlap(
        IReadOnlyList<string> left,
        IReadOnlyList<string> right,
        IReadOnlyDictionary<string, double>? tokenWeights = null)
    {
        if (left.Count == 0 || right.Count == 0)
        {
            return 0;
        }

        HashSet<string> leftSet = [.. left];
        HashSet<string> rightSet = [.. right];

        double Weight(string token) => tokenWeights?.GetValueOrDefault(token, 1.0) ?? 1.0;

        double shared = leftSet.Where(rightSet.Contains).Sum(Weight);
        double leftTotal = leftSet.Sum(Weight);
        double rightTotal = rightSet.Sum(Weight);

        // The smaller side decides: a long title padded with marketing words should not be punished for
        // the padding.
        double reference = Math.Min(leftTotal, rightTotal);

        return reference <= 0 ? 0 : shared / reference;
    }

    private static double AttributeAgreement(ExtractedEntities left, ExtractedEntities right)
    {
        int comparable = 0;
        int agreeing = 0;

        Compare(left.Platform, right.Platform);
        Compare(left.Franchise, right.Franchise);
        Compare(left.Brand, right.Brand);
        Compare(left.Capacity, right.Capacity);

        return comparable == 0 ? 0.5 : (double)agreeing / comparable;

        void Compare(string? a, string? b)
        {
            if (a is null || b is null)
            {
                return;
            }

            comparable++;

            if (string.Equals(a, b, StringComparison.Ordinal))
            {
                agreeing++;
            }
        }
    }

    private static bool Conflicts(string? left, string? right) =>
        left is not null && right is not null && !string.Equals(left, right, StringComparison.Ordinal);

    private static HashSet<string> Trigrams(string value)
    {
        HashSet<string> grams = new(StringComparer.Ordinal);

        if (string.IsNullOrEmpty(value))
        {
            return grams;
        }

        string padded = $"  {value} ";

        for (int index = 0; index + 3 <= padded.Length; index++)
        {
            grams.Add(padded.Substring(index, 3));
        }

        return grams;
    }
}
