using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Marketwatch.Core.Grouping;

/// <summary>Extraction rules for one product category.</summary>
public sealed record CategoryRules
{
    public required string Key { get; init; }

    /// <summary>Tokens that make this category the right one for a title.</summary>
    public IReadOnlyList<string> TriggerTokens { get; init; } = [];

    public IReadOnlyList<string> Brands { get; init; } = [];

    /// <summary>Platform key to the tokens that indicate it, e.g. <c>n64</c> to "n64", "nintendo64".</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Platforms { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>Franchise or product line key to its indicator tokens.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Franchises { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    public IReadOnlyList<string> Editions { get; init; } = [];

    /// <summary>Tokens marking hardware rather than software, e.g. "konsole", "bundle".</summary>
    public IReadOnlyList<string> HardwareTokens { get; init; } = [];
}

/// <summary>
/// The complete rule set. Loaded from JSON so a new platform or franchise never requires a code change —
/// the clustering quality of this application lives and dies by these lists, and they have to be
/// editable by whoever watches the market, not by whoever compiles the application.
/// </summary>
public sealed record GroupingRules
{
    private const string DefaultResourceName = "Marketwatch.Core.Grouping.Rules.default-grouping-rules.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly Lazy<GroupingRules> DefaultRules = new(LoadDefault);

    /// <summary>Accessories, spare parts and packaging — separated out and excluded from statistics.</summary>
    public IReadOnlyList<string> GenericAccessoryTokens { get; init; } = [];

    /// <summary>Tokens marking a lot of several items, which never belongs in a single-product group.</summary>
    public IReadOnlyList<string> BundleTokens { get; init; } = [];

    /// <summary>
    /// Words about condition, packaging, region or colour. They count towards similarity but can never
    /// serve as a product name — otherwise "Zelda Ocarina CIB" and "Zelda Ocarina Modul" would look like
    /// two different games.
    /// </summary>
    public IReadOnlyList<string> DescriptorTokens { get; init; } = [];

    public string CapacityPattern { get; init; } = @"\b(\d{1,4})\s?(gb|tb|mb)\b";

    public IReadOnlyList<CategoryRules> Categories { get; init; } = [];

    public static GroupingRules Default => DefaultRules.Value;

    public static GroupingRules Parse(string json) =>
        JsonSerializer.Deserialize<GroupingRules>(json, SerializerOptions)
        ?? throw new InvalidOperationException("Grouping rules could not be read.");

    private static GroupingRules LoadDefault()
    {
        using Stream stream = typeof(GroupingRules).Assembly.GetManifestResourceStream(DefaultResourceName)
            ?? throw new InvalidOperationException($"Embedded rule set {DefaultResourceName} is missing.");

        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }
}
