namespace Marketwatch.Core.Domain;

public static class ConditionExtensions
{
    /// <summary>
    /// Orders conditions from worst to best so cross-condition comparisons can be restricted to
    /// neighbouring steps: "used" on a classifieds site and "like new" on eBay are not the same offer.
    /// <see cref="Condition.Unknown"/> has no rank.
    /// </summary>
    public static int? Rank(this Condition condition) => condition switch
    {
        Condition.ForParts => 0,
        Condition.Defective => 1,
        Condition.Used => 2,
        Condition.LikeNew => 3,
        Condition.New => 4,
        _ => null,
    };

    /// <summary>
    /// Number of condition steps between two conditions, or <see langword="null"/> when either side is
    /// unknown and the comparison would be guesswork.
    /// </summary>
    public static int? StepsTo(this Condition condition, Condition other)
    {
        int? left = condition.Rank();
        int? right = other.Rank();

        return left is null || right is null ? null : Math.Abs(left.Value - right.Value);
    }
}
