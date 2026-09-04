namespace Marketwatch.Core.Domain;

/// <summary>
/// Explicit rules that bind a listing to a <c>watch_group</c>. Rules confirmed by the user survive every
/// re-clustering run — an automatic pipeline must never overwrite a correction the user made by hand.
/// Persisted as JSON.
/// </summary>
public sealed record MatchRules
{
    public static readonly MatchRules Empty = new();

    /// <summary>All of these terms must appear in the normalised title.</summary>
    public IReadOnlyList<string> RequiredTerms { get; init; } = [];

    /// <summary>None of these terms may appear in the normalised title.</summary>
    public IReadOnlyList<string> ForbiddenTerms { get; init; } = [];

    /// <summary>Optional regular expression applied to the normalised title.</summary>
    public string? TitlePattern { get; init; }

    /// <summary>Strong identifiers that pin a listing to this group regardless of its title.</summary>
    public IReadOnlyList<string> Identifiers { get; init; } = [];

    /// <summary>Optional platform token, e.g. <c>n64</c> or <c>switch</c>.</summary>
    public string? Platform { get; init; }

    /// <summary>Lower bound of the plausible effective price, in cents.</summary>
    public long? MinPriceCents { get; init; }

    /// <summary>Upper bound of the plausible effective price, in cents.</summary>
    public long? MaxPriceCents { get; init; }

    public bool IsEmpty =>
        RequiredTerms.Count == 0
        && ForbiddenTerms.Count == 0
        && Identifiers.Count == 0
        && TitlePattern is null
        && Platform is null
        && MinPriceCents is null
        && MaxPriceCents is null;
}
