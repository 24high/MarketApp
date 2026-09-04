using System.Text.RegularExpressions;
using Marketwatch.Core.Domain;

namespace Marketwatch.Core.Grouping;

/// <summary>Structured attributes pulled out of a listing title.</summary>
public sealed record ExtractedEntities
{
    public string? Category { get; init; }

    public string? Brand { get; init; }

    /// <summary>Product line or franchise, e.g. <c>zelda</c>.</summary>
    public string? Franchise { get; init; }

    /// <summary>Platform, e.g. <c>n64</c>. Two listings with different platforms are never the same product.</summary>
    public string? Platform { get; init; }

    public IReadOnlyList<string> Editions { get; init; } = [];

    public string? Capacity { get; init; }

    /// <summary>Accessory, spare part or packaging rather than the product itself.</summary>
    public bool IsAccessory { get; init; }

    /// <summary>A lot of several items; its price says nothing about any single product.</summary>
    public bool IsBundle { get; init; }

    public bool IsHardware { get; init; }

    /// <summary>Remaining tokens after normalisation and noise removal.</summary>
    public IReadOnlyList<string> Tokens { get; init; } = [];

    /// <summary>Attributes that identify the product, used as the clustering block key.</summary>
    public string BlockKey => $"{Platform ?? "?"}|{Franchise ?? "?"}|{(IsAccessory ? "acc" : IsHardware ? "hw" : "sw")}";
}

/// <summary>
/// Pulls brand, franchise, platform, edition and capacity out of a title using the configured rules.
/// <para>
/// This is what makes the difference between a useful group and a meaningless one: "Zelda Ocarina of
/// Time N64" and "Zelda Breath of the Wild Switch" share most of their words, and only the platform and
/// title tokens tell them apart.
/// </para>
/// </summary>
public sealed class EntityExtractor(GroupingRules rules)
{
    private readonly Regex _capacityRegex = new(
        rules.CapacityPattern,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    public GroupingRules Rules { get; } = rules;

    public ExtractedEntities Extract(string? title, ProductIdentifiers? identifiers = null)
    {
        string normalized = TitleNormalizer.Normalize(title);
        IReadOnlyList<string> tokens = TitleNormalizer.Tokenize(title);
        HashSet<string> tokenSet = [.. tokens];

        // Tokens are also compared without spaces so "nintendo 64" matches the token "nintendo64".
        string collapsed = normalized.Replace(" ", string.Empty, StringComparison.Ordinal);

        CategoryRules? category = ResolveCategory(tokenSet, collapsed);

        bool isAccessory = Rules.GenericAccessoryTokens.Any(token => Contains(tokenSet, collapsed, token));
        bool isBundle = Rules.BundleTokens.Any(token => Contains(tokenSet, collapsed, token));

        Match capacity = _capacityRegex.Match(normalized);

        return new ExtractedEntities
        {
            Category = category?.Key,
            Brand = category?.Brands.FirstOrDefault(brand => Contains(tokenSet, collapsed, brand)),
            Platform = ResolveFromMap(category?.Platforms, tokenSet, collapsed),
            Franchise = ResolveFromMap(category?.Franchises, tokenSet, collapsed),
            Editions = category is null
                ? []
                : [.. category.Editions.Where(edition => Contains(tokenSet, collapsed, edition))],
            Capacity = capacity.Success ? capacity.Value.Replace(" ", string.Empty, StringComparison.Ordinal) : null,
            IsAccessory = isAccessory,
            IsBundle = isBundle,
            IsHardware = category?.HardwareTokens.Any(token => Contains(tokenSet, collapsed, token)) ?? false,
            Tokens = tokens,
        };
    }

    private CategoryRules? ResolveCategory(HashSet<string> tokens, string collapsed)
    {
        CategoryRules? best = null;
        int bestScore = 0;

        foreach (CategoryRules category in Rules.Categories)
        {
            int score = category.TriggerTokens.Count(token => Contains(tokens, collapsed, token))
                + category.Franchises.Values.Count(values => values.Any(value => Contains(tokens, collapsed, value)));

            if (score > bestScore)
            {
                best = category;
                bestScore = score;
            }
        }

        return best;
    }

    private static string? ResolveFromMap(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? map,
        HashSet<string> tokens,
        string collapsed)
    {
        if (map is null)
        {
            return null;
        }

        string? match = null;
        int matchLength = 0;

        foreach ((string key, IReadOnlyList<string> values) in map)
        {
            foreach (string value in values)
            {
                // The longest hit wins so "3ds" is not swallowed by "ds".
                if (Contains(tokens, collapsed, value) && value.Length > matchLength)
                {
                    match = key;
                    matchLength = value.Length;
                }
            }
        }

        return match;
    }

    private static bool Contains(HashSet<string> tokens, string collapsed, string needle) =>
        tokens.Contains(needle) || (needle.Length >= 4 && collapsed.Contains(needle, StringComparison.Ordinal));
}
