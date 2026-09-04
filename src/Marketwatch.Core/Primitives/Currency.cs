namespace Marketwatch.Core.Primitives;

/// <summary>
/// Currencies the application can handle. Stored as text in the database so migrations stay readable.
/// </summary>
public enum Currency
{
    /// <summary>Euro — the default for the German, Austrian and most other supported marketplaces.</summary>
    Eur = 0,

    /// <summary>Swiss franc, required for ricardo.ch.</summary>
    Chf = 1,

    /// <summary>US dollar.</summary>
    Usd = 2,

    /// <summary>Pound sterling.</summary>
    Gbp = 3,
}
