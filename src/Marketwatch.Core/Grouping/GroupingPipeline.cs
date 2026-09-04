using System.Globalization;
using Marketwatch.Core.Domain;

namespace Marketwatch.Core.Grouping;

/// <summary>
/// Splits the hits of one watch into product groups.
/// <para>
/// A search term is not a product. "Nintendo" returns Mario, Zelda, consoles, controllers and cables in
/// one pile, and a median over that pile sits between a three-euro cable and a four-hundred-euro
/// collector's edition — it describes nothing that exists. Everything downstream (statistics, margins,
/// arbitrage) therefore works on the groups this pipeline produces, never on the raw watch.
/// </para>
/// <para>
/// The order matters: identifiers beat titles, titles beat price, and price may only ever split a group,
/// never merge one. Two listings that agree on the price but not on the product are the classic way to
/// end up with a confident, wrong reference price.
/// </para>
/// </summary>
public sealed class GroupingPipeline(GroupingRules rules, GroupingOptions? options = null)
{
    private readonly EntityExtractor _extractor = new(rules);
    private readonly HashSet<string> _descriptorTokens = [.. rules.DescriptorTokens];
    private readonly GroupingOptions _options = options ?? GroupingOptions.Default;

    /// <summary>Similarity ceiling for two titles whose identifying words differ.</summary>
    private const double DistinctProductCeiling = 0.45;

    /// <summary>Below this inverse document frequency a token is too common to identify anything.</summary>
    private const double MinimumSignatureWeight = 1.3;

    /// <summary>Token weights of the current run; rebuilt for every call because they are watch specific.</summary>
    private Dictionary<string, double> _tokenWeights = new(StringComparer.Ordinal);

    public GroupingResult Group(IReadOnlyList<GroupingCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count == 0)
        {
            return GroupingResult.Empty;
        }

        List<Item> items = [.. candidates.Select(candidate => new Item(
            candidate,
            TitleNormalizer.NormalizeAndStripNoise(candidate.Title),
            _extractor.Extract(candidate.Title, candidate.Identifiers)))];

        // Inverse document frequency across the whole watch: words that appear everywhere ("nintendo",
        // "switch") must not drive two different games into one group.
        _tokenWeights = BuildInverseDocumentFrequency(items);

        List<ProposedGroup> groups = [];

        // 1. Accessories and lots leave the product population entirely. Keeping a cable in the same
        //    sample as the game it belongs to is the single biggest source of nonsense statistics.
        List<Item> accessories = [.. items.Where(item => item.Entities.IsAccessory)];
        List<Item> bundles = [.. items.Where(item => !item.Entities.IsAccessory && item.Entities.IsBundle)];
        List<Item> products = [.. items.Where(item => !item.Entities.IsAccessory && !item.Entities.IsBundle)];

        if (accessories.Count > 0)
        {
            groups.Add(BuildGroup("Zubehör & Ersatzteile", accessories, isNoise: true));
        }

        if (bundles.Count > 0)
        {
            groups.Add(BuildGroup("Konvolute & Sammlungen", bundles, isNoise: true));
        }

        // 2. Identifiers outrank every heuristic: same EAN means same product.
        List<List<Item>> preClustered = GroupByIdentifier(products);

        // 3. Cluster inside blocks of identical platform and franchise, then merge similar clusters.
        foreach (IGrouping<string, List<Item>> block in preClustered.GroupBy(cluster => cluster[0].Entities.BlockKey, StringComparer.Ordinal))
        {
            foreach (List<Item> cluster in ClusterBlock([.. block]))
            {
                // 4. Price may split, never merge.
                foreach (List<Item> part in SplitByPrice(cluster))
                {
                    groups.Add(BuildGroup(null, part, isNoise: false));
                }
            }
        }

        return new GroupingResult(AssignSortOrder(groups));
    }

    /// <summary>Merges candidates that share a strong identifier, before any title heuristic runs.</summary>
    private static List<List<Item>> GroupByIdentifier(List<Item> items)
    {
        Dictionary<string, List<Item>> byIdentifier = new(StringComparer.Ordinal);
        List<List<Item>> result = [];

        foreach (Item item in items)
        {
            List<(string Kind, string Value)> identifiers = [.. item.Candidate.Identifiers
                .Normalized()
                .InPriorityOrder()];

            if (identifiers.Count == 0)
            {
                result.Add([item]);
                continue;
            }

            string key = $"{identifiers[0].Kind}:{identifiers[0].Value}";

            if (byIdentifier.TryGetValue(key, out List<Item>? existing))
            {
                existing.Add(item);
            }
            else
            {
                List<Item> created = [item];
                byIdentifier[key] = created;
                result.Add(created);
            }
        }

        return result;
    }

    /// <summary>
    /// Leader clustering followed by a merge pass. Chosen over full agglomerative clustering because it
    /// stays linear in the number of clusters and, more importantly, is deterministic: the same input
    /// must always produce the same groups, or every time series in the application breaks.
    /// </summary>
    private List<List<Item>> ClusterBlock(List<List<Item>> preClustered)
    {
        // Shorter titles first: they carry fewer accidental words and make better cluster seeds.
        List<List<Item>> seeds = [.. preClustered.OrderBy(cluster => cluster[0].Normalized.Length)
            .ThenBy(cluster => cluster[0].Normalized, StringComparer.Ordinal)];

        List<List<Item>> clusters = [];

        foreach (List<Item> incoming in seeds)
        {
            Item probe = incoming[0];
            List<Item>? best = null;
            double bestScore = _options.ClusterThreshold;

            foreach (List<Item> cluster in clusters)
            {
                double score = ClusterSimilarity(cluster, probe);

                if (score >= bestScore)
                {
                    best = cluster;
                    bestScore = score;
                }
            }

            if (best is null)
            {
                clusters.Add([.. incoming]);
            }
            else
            {
                best.AddRange(incoming);
            }
        }

        return MergeSimilarClusters(clusters);
    }

    private List<List<Item>> MergeSimilarClusters(List<List<Item>> clusters)
    {
        bool merged = true;

        while (merged)
        {
            merged = false;

            for (int left = 0; left < clusters.Count && !merged; left++)
            {
                for (int right = left + 1; right < clusters.Count; right++)
                {
                    if (ClustersAreSimilar(clusters[left], clusters[right]))
                    {
                        clusters[left].AddRange(clusters[right]);
                        clusters.RemoveAt(right);
                        merged = true;
                        break;
                    }
                }
            }
        }

        return clusters;
    }

    private bool ClustersAreSimilar(List<Item> left, List<Item> right)
    {
        // Average linkage over a bounded sample keeps this predictable on large groups.
        IEnumerable<Item> leftSample = left.Take(12);
        IEnumerable<Item> rightSample = [.. right.Take(12)];

        double total = 0;
        int pairs = 0;

        foreach (Item leftItem in leftSample)
        {
            foreach (Item rightItem in rightSample)
            {
                total += Similarity(leftItem, rightItem);
                pairs++;
            }
        }

        return pairs > 0 && total / pairs >= _options.MergeThreshold;
    }

    private double ClusterSimilarity(List<Item> cluster, Item probe)
    {
        double total = 0;
        int count = 0;

        foreach (Item member in cluster.Take(12))
        {
            total += Similarity(member, probe);
            count++;
        }

        return count == 0 ? 0 : total / count;
    }

    private double Similarity(Item left, Item right)
    {
        double similarity = TitleSimilarity.Compute(
            left.Normalized,
            left.Entities,
            right.Normalized,
            right.Entities,
            _tokenWeights);

        // Two titles can share almost every word and still be different products: "Super Mario Odyssey
        // Nintendo Switch" and "Mario Kart 8 Deluxe Nintendo Switch" agree on three of four words. What
        // separates them is the rarest word on each side - the product name. If each side carries such a
        // word that the other does not have at all, the similarity is capped below the cluster
        // threshold, whatever the rest of the wording suggests.
        string? leftSignature = SignatureToken(left);
        string? rightSignature = SignatureToken(right);

        if (leftSignature is not null
            && rightSignature is not null
            && !string.Equals(leftSignature, rightSignature, StringComparison.Ordinal)
            && !right.Entities.Tokens.Contains(leftSignature, StringComparer.Ordinal)
            && !left.Entities.Tokens.Contains(rightSignature, StringComparer.Ordinal))
        {
            return Math.Min(similarity, DistinctProductCeiling);
        }

        return similarity;
    }

    /// <summary>The rarest token of a title, which is normally the product name itself.</summary>
    private string? SignatureToken(Item item)
    {
        string? best = null;
        double bestWeight = 0;

        foreach (string token in item.Entities.Tokens)
        {
            // Condition and packaging words are rare but describe the state of an item, not the item.
            if (_descriptorTokens.Contains(token))
            {
                continue;
            }

            double weight = _tokenWeights.GetValueOrDefault(token, 1.0);

            if (weight > bestWeight
                || (Math.Abs(weight - bestWeight) < 0.0001
                    && best is not null
                    && string.CompareOrdinal(token, best) < 0))
            {
                best = token;
                bestWeight = weight;
            }
        }

        // A token that is not rarer than average identifies nothing.
        return bestWeight > MinimumSignatureWeight ? best : null;
    }

    /// <summary>
    /// idf(t) = ln(N / df(t)) + 1. A token in every listing scores 1, a token in one listing out of a
    /// hundred scores about 5.6 — which is exactly the ratio in which they identify a product.
    /// </summary>
    private static Dictionary<string, double> BuildInverseDocumentFrequency(List<Item> items)
    {
        Dictionary<string, int> documentFrequency = new(StringComparer.Ordinal);

        foreach (Item item in items)
        {
            foreach (string token in item.Entities.Tokens.Distinct(StringComparer.Ordinal))
            {
                documentFrequency[token] = documentFrequency.GetValueOrDefault(token) + 1;
            }
        }

        Dictionary<string, double> weights = new(StringComparer.Ordinal);
        double total = Math.Max(1, items.Count);

        foreach ((string token, int frequency) in documentFrequency)
        {
            weights[token] = Math.Log(total / frequency) + 1;
        }

        return weights;
    }

    /// <summary>
    /// Splits a cluster when its prices form two clearly separated levels. Same title, prices an order
    /// of magnitude apart: that is a loose cartridge next to a complete boxed copy, not one product.
    /// </summary>
    private List<List<Item>> SplitByPrice(List<Item> cluster)
    {
        List<long> prices = [.. cluster
            .Select(item => item.Candidate.EffectivePriceCents)
            .Where(price => price is > 0)
            .Select(price => price!.Value)];

        PriceSplitSuggestion? split = PriceDistribution.SuggestSplit(
            prices,
            minimumSideSize: 3,
            minimumMedianFactor: _options.SplitMedianFactor * 2);

        // Only a very pronounced gap splits automatically; a milder one becomes a suggestion to the user.
        if (split is null)
        {
            return [cluster];
        }

        List<Item> lower = [.. cluster.Where(item =>
            item.Candidate.EffectivePriceCents is null || item.Candidate.EffectivePriceCents <= split.LowerBoundaryCents)];
        List<Item> upper = [.. cluster.Where(item =>
            item.Candidate.EffectivePriceCents is not null && item.Candidate.EffectivePriceCents > split.LowerBoundaryCents)];

        return lower.Count == 0 || upper.Count == 0 ? [cluster] : [lower, upper];
    }

    private ProposedGroup BuildGroup(string? fixedLabel, List<Item> members, bool isNoise)
    {
        List<long> prices = [.. members
            .Select(item => item.Candidate.EffectivePriceCents)
            .Where(price => price is > 0)
            .Select(price => price!.Value)];

        double cohesion = ComputeCohesion(members);
        string? platform = MostCommon(members.Select(item => item.Entities.Platform));
        string? franchise = MostCommon(members.Select(item => item.Entities.Franchise));

        string label = fixedLabel ?? BuildLabel(members, platform, cohesion);
        Dictionary<string, double> tokenWeights = BuildTokenWeights(members);

        return new ProposedGroup
        {
            Label = label,
            Slug = Slugify(label),
            ListingIds = [.. members.Select(item => item.Candidate.ListingId)],
            IsNoise = isNoise,
            Platform = platform,
            Franchise = franchise,
            Cohesion = cohesion,
            PriceVariationCoefficient = PriceDistribution.VariationCoefficient(prices),
            SplitSuggestion = isNoise
                ? null
                : PriceDistribution.SuggestSplit(prices, minimumSideSize: 3, minimumMedianFactor: _options.SplitMedianFactor),
            Centroid = new GroupCentroid
            {
                TokenWeights = tokenWeights,
                MedianPriceCents = prices.Count > 0 ? PriceDistribution.Median(prices) : null,
            },
            MatchRules = BuildMatchRules(tokenWeights, platform, prices),
            MemberConfidence = members.ToDictionary(
                item => item.Candidate.ListingId,
                item => MemberConfidence(item, members, cohesion)),
        };
    }

    private double ComputeCohesion(List<Item> members)
    {
        if (members.Count < 2)
        {
            return 1.0;
        }

        List<Item> sample = [.. members.Take(20)];
        double total = 0;
        int pairs = 0;

        for (int left = 0; left < sample.Count; left++)
        {
            for (int right = left + 1; right < sample.Count; right++)
            {
                total += Similarity(sample[left], sample[right]);
                pairs++;
            }
        }

        return pairs == 0 ? 1.0 : total / pairs;
    }

    private double MemberConfidence(Item item, List<Item> members, double cohesion)
    {
        if (members.Count < 2)
        {
            return 0.6;
        }

        double total = 0;
        int count = 0;

        foreach (Item other in members.Take(20))
        {
            if (ReferenceEquals(other, item))
            {
                continue;
            }

            total += Similarity(item, other);
            count++;
        }

        double average = count == 0 ? cohesion : total / count;
        return Math.Clamp(average, 0, 1);
    }

    private string BuildLabel(List<Item> members, string? platform, double cohesion)
    {
        Dictionary<string, int> frequency = new(StringComparer.Ordinal);
        Dictionary<string, double> position = new(StringComparer.Ordinal);

        foreach (Item member in members)
        {
            for (int index = 0; index < member.Entities.Tokens.Count; index++)
            {
                string token = member.Entities.Tokens[index];
                frequency[token] = frequency.GetValueOrDefault(token) + 1;
                position[token] = position.GetValueOrDefault(token) + index;
            }
        }

        int threshold = Math.Max(1, (int)Math.Ceiling(members.Count * 0.6));

        List<string> tokens = [.. frequency
            .Where(entry => entry.Value >= threshold)
            .OrderBy(entry => position[entry.Key] / entry.Value)
            .Select(entry => entry.Key)
            .Take(_options.MaxLabelTokens)];

        if (tokens.Count == 0)
        {
            tokens = [.. members[0].Entities.Tokens.Take(_options.MaxLabelTokens)];
        }

        string core = string.Join(' ', tokens.Select(Capitalize));

        if (core.Length == 0)
        {
            core = "Unbenannte Gruppe";
        }

        if (platform is not null)
        {
            core += $" ({platform.ToUpperInvariant()})";
        }

        // An uncertain label is marked rather than asserted; the user decides, not the clusterer.
        return cohesion < _options.UncertainLabelCohesion ? core + " (?)" : core;
    }

    private static Dictionary<string, double> BuildTokenWeights(List<Item> members)
    {
        Dictionary<string, double> counts = new(StringComparer.Ordinal);

        foreach (string token in members.SelectMany(member => member.Entities.Tokens))
        {
            counts[token] = counts.GetValueOrDefault(token) + 1;
        }

        double total = counts.Values.Sum();

        return total <= 0
            ? counts
            : counts
                .OrderByDescending(entry => entry.Value)
                .Take(40)
                .ToDictionary(entry => entry.Key, entry => entry.Value / total, StringComparer.Ordinal);
    }

    private static MatchRules BuildMatchRules(
        Dictionary<string, double> tokenWeights,
        string? platform,
        List<long> prices)
    {
        List<string> required = [.. tokenWeights
            .OrderByDescending(entry => entry.Value)
            .Take(3)
            .Select(entry => entry.Key)];

        long? median = prices.Count > 0 ? PriceDistribution.Median(prices) : null;

        return new MatchRules
        {
            RequiredTerms = required,
            Platform = platform,

            // A generous plausibility corridor: it should catch a cable priced like a console, not
            // narrow the group down to today's price level.
            MinPriceCents = median is null ? null : Math.Max(1, median.Value / 10),
            MaxPriceCents = median is null ? null : median.Value * 10,
        };
    }

    private static List<ProposedGroup> AssignSortOrder(List<ProposedGroup> groups) =>
        [.. DisambiguateLabels(groups)
            .OrderBy(group => group.IsNoise)
            .ThenByDescending(group => group.Size)
            .ThenBy(group => group.Label, StringComparer.Ordinal)];

    /// <summary>
    /// Two groups can end up with the same label when their titles are equally generic — the classic
    /// case being cheap games and expensive consoles that all just say "Nintendo Switch". The price
    /// level is what separates them, so that is what goes into the label. Without this the user sees two
    /// identical rows and has no way to tell which is which.
    /// </summary>
    private static List<ProposedGroup> DisambiguateLabels(List<ProposedGroup> groups)
    {
        List<ProposedGroup> result = [];

        foreach (IGrouping<string, ProposedGroup> byLabel in groups.GroupBy(group => group.Label, StringComparer.Ordinal))
        {
            if (byLabel.Count() == 1)
            {
                result.AddRange(byLabel);
                continue;
            }

            foreach (ProposedGroup group in byLabel)
            {
                long? median = group.Centroid.MedianPriceCents;

                result.Add(median is null
                    ? group
                    : group with
                    {
                        Label = string.Create(
                            CultureInfo.CurrentCulture,
                            $"{group.Label} · um {median.Value / 100m:N0} €"),
                        Slug = $"{group.Slug}-{median.Value / 100}",
                    });
            }
        }

        return result;
    }

    private static string? MostCommon(IEnumerable<string?> values)
    {
        return values
            .Where(value => value is not null)
            .GroupBy(value => value!, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .FirstOrDefault()?.Key;
    }

    private static string Capitalize(string token) =>
        token.Length == 0
            ? token
            : char.ToUpper(token[0], CultureInfo.InvariantCulture) + token[1..];

    private static string Slugify(string label)
    {
        string normalized = TitleNormalizer.Normalize(label);
        return normalized.Replace(' ', '-').Trim('-');
    }

    private sealed record Item(GroupingCandidate Candidate, string Normalized, ExtractedEntities Entities);
}
