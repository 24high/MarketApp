using System.Text.RegularExpressions;
using Marketwatch.Core.Domain;

namespace Marketwatch.Core.Grouping;

/// <summary>
/// Matches a listing or a freshly proposed group against groups that already exist.
/// <para>
/// This is what keeps groups stable across crawls. If the pipeline invented new groups every run, every
/// price time series would restart from scratch and the whole trend view would be worthless — so new
/// listings are matched against existing centroids and rules first, and only what fits nowhere starts
/// a new group.
/// </para>
/// </summary>
public static class GroupMatcher
{
    /// <summary>Cosine similarity of two token weight vectors, between 0 and 1.</summary>
    public static double CentroidSimilarity(GroupCentroid left, GroupCentroid right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        if (left.TokenWeights.Count == 0 || right.TokenWeights.Count == 0)
        {
            return 0;
        }

        double dot = 0;

        foreach ((string token, double weight) in left.TokenWeights)
        {
            if (right.TokenWeights.TryGetValue(token, out double otherWeight))
            {
                dot += weight * otherWeight;
            }
        }

        double leftNorm = Math.Sqrt(left.TokenWeights.Values.Sum(weight => weight * weight));
        double rightNorm = Math.Sqrt(right.TokenWeights.Values.Sum(weight => weight * weight));

        return leftNorm <= 0 || rightNorm <= 0 ? 0 : dot / (leftNorm * rightNorm);
    }

    /// <summary>
    /// Whether a listing satisfies the explicit rules of a group. Rules the user confirmed always win
    /// over the automatic clustering, so this is checked before anything is clustered.
    /// </summary>
    public static bool MatchesRules(
        MatchRules rules,
        string title,
        long? effectivePriceCents,
        ProductIdentifiers? identifiers = null,
        string? platform = null)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.IsEmpty)
        {
            return false;
        }

        if (identifiers is not null && rules.Identifiers.Count > 0)
        {
            IEnumerable<string> values = identifiers.Normalized().InPriorityOrder().Select(entry => entry.Value);

            if (values.Any(value => rules.Identifiers.Contains(value, StringComparer.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        string normalized = TitleNormalizer.Normalize(title);

        foreach (string forbidden in rules.ForbiddenTerms)
        {
            if (normalized.Contains(TitleNormalizer.Normalize(forbidden), StringComparison.Ordinal))
            {
                return false;
            }
        }

        foreach (string required in rules.RequiredTerms)
        {
            if (!normalized.Contains(TitleNormalizer.Normalize(required), StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (rules.TitlePattern is { Length: > 0 } pattern
            && !Regex.IsMatch(normalized, pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200)))
        {
            return false;
        }

        if (rules.Platform is not null && platform is not null
            && !string.Equals(rules.Platform, platform, StringComparison.Ordinal))
        {
            return false;
        }

        if (effectivePriceCents is { } price)
        {
            if (rules.MinPriceCents is { } min && price < min)
            {
                return false;
            }

            if (rules.MaxPriceCents is { } max && price > max)
            {
                return false;
            }
        }

        // Rules that only contain a price range are not enough to claim a product identity.
        return rules.RequiredTerms.Count > 0 || rules.TitlePattern is not null || rules.Identifiers.Count > 0;
    }
}
