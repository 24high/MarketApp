namespace Marketwatch.Core.Domain;

/// <summary>
/// Item condition. Stored as text in the database; the names are part of the persisted schema and must
/// not be renamed without a migration (see <c>EnumNamesAreStableTests</c>).
/// </summary>
public enum Condition
{
    Unknown = 0,
    New = 1,
    LikeNew = 2,
    Used = 3,
    Defective = 4,
    ForParts = 5,
}

public enum ListingType
{
    Unknown = 0,

    /// <summary>Auction with a real end time; the only case that allows a hard sold/unsold verdict.</summary>
    Auction = 1,

    /// <summary>Fixed price ("Sofort-Kaufen").</summary>
    Fixed = 2,

    /// <summary>Fixed price accepting offers.</summary>
    BestOffer = 3,

    /// <summary>Classified ad without an end time, e.g. Kleinanzeigen.</summary>
    Classified = 4,
}

public enum Outcome
{
    /// <summary>Not decided yet — the listing is still being observed.</summary>
    Active = 0,
    Sold = 1,
    Unsold = 2,

    /// <summary>Observation ended without a usable signal, e.g. the search stopped covering the listing.</summary>
    Unknown = 3,
}

public enum OutcomeConfidence
{
    Low = 0,
    Medium = 1,
    High = 2,
}

/// <summary>
/// Why an outcome was assigned. Kept alongside the outcome so any sold verdict stays auditable in the UI.
/// </summary>
public enum OutcomeReason
{
    Unknown = 0,

    /// <summary>Still observed in the latest crawl.</summary>
    StillActive = 1,

    /// <summary>Auction listing vanished before its scheduled end — buy-it-now was taken or it ended early.</summary>
    DisappearedBeforeScheduledEnd = 2,

    /// <summary>Auction reached its end time with at least one bid and the reserve met.</summary>
    EndedWithBids = 3,

    /// <summary>Auction reached its end time without bids.</summary>
    EndedWithoutBids = 4,

    /// <summary>Fixed price or classified listing vanished; sold is likely but deletion is possible.</summary>
    DisappearedWithoutEndTime = 5,

    /// <summary>An identical listing reappeared under a new id, so the predecessor did not sell.</summary>
    Relisted = 6,

    /// <summary>The marketplace itself reported the sale, e.g. an eBay sold-items result page.</summary>
    ReportedByMarketplace = 7,

    /// <summary>Observation is right-censored: the listing is still running at the end of the window.</summary>
    StillRunningAtCensoring = 8,
}

public enum SellerType
{
    Unknown = 0,
    Private = 1,
    Commercial = 2,
}

public enum WatchGroupOrigin
{
    /// <summary>Created by the clustering pipeline.</summary>
    Auto = 0,

    /// <summary>Created by the user with explicit rules.</summary>
    Manual = 1,

    /// <summary>Result of merging two or more groups.</summary>
    Merged = 2,
}

/// <summary>German VAT treatment; changes the margin substantially, see docs/METHODIK.md.</summary>
public enum TaxationMode
{
    /// <summary>Small business under § 19 UStG — no VAT is charged and none is deducted.</summary>
    SmallBusiness = 0,

    /// <summary>Standard taxation — VAT on the full selling price.</summary>
    Standard = 1,

    /// <summary>Margin scheme under § 25a UStG — VAT only on the difference between purchase and sale.</summary>
    MarginScheme = 2,
}

/// <summary>Controls which kind of data source may run at all.</summary>
public enum LegalMode
{
    /// <summary>Only adapters backed by an official API.</summary>
    ApiOnly = 0,

    /// <summary>Official APIs plus publicly reachable pages.</summary>
    ApiPlusPublic = 1,
}

/// <summary>Time window a statistics row was computed over.</summary>
public enum StatisticsWindow
{
    Last24Hours = 0,
    Last7Days = 1,
    Last30Days = 2,
    Last90Days = 3,
}

/// <summary>
/// Which side of the market a statistics row describes. Sold and listed prices must never be mixed:
/// listed prices are what sellers hope for, sold prices are what buyers actually paid.
/// </summary>
public enum PriceSampleKind
{
    /// <summary>Currently active listings — asking prices.</summary>
    Active = 0,

    /// <summary>Listings with a sold outcome — the reference for every margin calculation.</summary>
    Sold = 1,
}

/// <summary>Lifecycle of a detected trading opportunity, including the reality check after a purchase.</summary>
public enum OpportunityStatus
{
    Open = 0,
    Watched = 1,
    Dismissed = 2,
    Purchased = 3,
    Resold = 4,
    Expired = 5,
}
