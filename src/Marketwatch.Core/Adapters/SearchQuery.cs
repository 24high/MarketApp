using Marketwatch.Core.Domain;

namespace Marketwatch.Core.Adapters;

/// <summary>What an adapter should look for. Adapters translate this into their own query syntax and
/// silently ignore what their marketplace cannot express — the crawl pipeline filters again afterwards,
/// so a marketplace without a price filter still yields correct results, only more traffic.</summary>
public sealed record SearchQuery
{
    public required string Term { get; init; }

    public IReadOnlyList<string> ExcludedTerms { get; init; } = [];

    public string? Category { get; init; }

    public IReadOnlyList<Condition> Conditions { get; init; } = [];

    public long? MinPriceCents { get; init; }

    public long? MaxPriceCents { get; init; }

    /// <summary>Ask for completed/sold listings where the marketplace exposes them.</summary>
    public bool SoldOnly { get; init; }

    public SearchSortOrder SortOrder { get; init; } = SearchSortOrder.NewlyListed;

    /// <summary>Upper bound of results to stream; protects against endless paging.</summary>
    public int MaxResults { get; init; } = 200;

    public string? PostalCode { get; init; }

    public int? RadiusKm { get; init; }
}

public enum SearchSortOrder
{
    BestMatch = 0,
    NewlyListed = 1,
    PriceAscending = 2,
    EndingSoonest = 3,
}
