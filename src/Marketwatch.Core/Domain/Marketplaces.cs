namespace Marketwatch.Core.Domain;

/// <summary>
/// Canonical marketplace keys. They are persisted in the <c>listings</c> table and used as the DI key of
/// the matching adapter, so they must stay stable.
/// </summary>
public static class Marketplaces
{
    public const string Ebay = "ebay";
    public const string EbayKleinanzeigen = "kleinanzeigen";
    public const string Amazon = "amazon";
    public const string Vinted = "vinted";
    public const string Hood = "hood";
    public const string Rakuten = "rakuten";
    public const string Booklooker = "booklooker";
    public const string Momox = "momox";
    public const string Catawiki = "catawiki";
    public const string Etsy = "etsy";
    public const string Discogs = "discogs";
    public const string Refurbed = "refurbed";
    public const string Backmarket = "backmarket";
    public const string Willhaben = "willhaben";
    public const string Ricardo = "ricardo";

    /// <summary>Price comparison site; supplies the price of the same product when bought new.</summary>
    public const string Idealo = "idealo";

    /// <summary>Marketplaces an adapter exists or is planned for, in the order they are rolled out.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Ebay,
        EbayKleinanzeigen,
        Vinted,
        Hood,
        Amazon,
        Rakuten,
        Booklooker,
        Momox,
        Catawiki,
        Etsy,
        Discogs,
        Refurbed,
        Backmarket,
        Willhaben,
        Ricardo,
        Idealo,
    ];
}
