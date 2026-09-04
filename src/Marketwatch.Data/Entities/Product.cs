namespace Marketwatch.Data.Entities;

/// <summary>
/// Canonical product identity listings are matched against. A product exists only where a real identity
/// could be established (identifier or a confirmed match); everything else stays at group level.
/// </summary>
public class Product
{
    public long Id { get; set; }

    public long? WatchGroupId { get; set; }

    public WatchGroup? WatchGroup { get; set; }

    /// <summary>Title after normalisation: lower case, no diacritics, no marketplace noise.</summary>
    public required string NormalizedTitle { get; set; }

    public string? Ean { get; set; }

    public string? Asin { get; set; }

    public string? Isbn { get; set; }

    public string? Mpn { get; set; }

    public string? Brand { get; set; }

    public string? Model { get; set; }

    public string? Category { get; set; }

    /// <summary>Structured attributes such as platform, edition, capacity or colour.</summary>
    public IReadOnlyDictionary<string, string> Attributes { get; set; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<Listing> Listings { get; } = [];
}
