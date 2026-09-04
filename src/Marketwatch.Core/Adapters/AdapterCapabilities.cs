namespace Marketwatch.Core.Adapters;

/// <summary>
/// What an adapter can actually deliver. The evaluation layer reads this instead of hard-coding
/// marketplace names: a marketplace without end times needs censored survival analysis, one without
/// sold data cannot supply a reference price at all.
/// </summary>
public sealed record AdapterCapabilities
{
    public bool HasAuctions { get; init; }

    public bool HasEndTime { get; init; }

    public bool HasCondition { get; init; }

    /// <summary>Whether the marketplace exposes completed sales, the only hard sold signal.</summary>
    public bool HasSoldData { get; init; }

    /// <summary>Whether this adapter talks to an official API rather than reading public pages.</summary>
    public bool HasApi { get; init; }

    public bool HasShippingCost { get; init; }

    public bool HasSellerType { get; init; }

    public bool SupportsPostalRadius { get; init; }

    /// <summary>Results a single search can return before the marketplace stops paging.</summary>
    public int MaxResultsPerSearch { get; init; } = 200;
}
