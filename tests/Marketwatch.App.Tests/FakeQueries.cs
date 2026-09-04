using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Services.Queries;

namespace Marketwatch.App.Tests;

/// <summary>Query layer under test control, so view models can be exercised without a database.</summary>
internal sealed class FakeQueries : IMarketwatchQueries
{
    public DashboardSummary Dashboard { get; set; } = DashboardSummary.Empty;

    public List<WatchRow> Watches { get; } = [];

    public List<GroupRow> Groups { get; } = [];

    public List<ListingRow> Listings { get; } = [];

    public List<OpportunityRow> Tracked { get; } = [];

    public List<OpportunityRow> Discovery { get; } = [];

    public Task<DashboardSummary> GetDashboardAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Dashboard);

    public Task<IReadOnlyList<WatchRow>> GetWatchesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WatchRow>>(Watches);

    public Task<IReadOnlyList<GroupRow>> GetGroupsAsync(long watchId, bool includeNoise, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<GroupRow>>(
            [.. Groups.Where(group => includeNoise || !group.IsNoise)]);

    public Task<IReadOnlyList<ListingRow>> GetListingsAsync(long groupId, int skip, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ListingRow>>([.. Listings.Skip(skip).Take(take)]);

    public Task<int> CountListingsAsync(long groupId, CancellationToken cancellationToken) =>
        Task.FromResult(Listings.Count);

    public Task<GroupChartData> GetGroupChartsAsync(long groupId, CancellationToken cancellationToken) =>
        Task.FromResult(GroupChartData.Empty);

    public Task<IReadOnlyList<OpportunityRow>> GetOpportunitiesAsync(bool discovery, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OpportunityRow>>(discovery ? Discovery : Tracked);
}

internal static class TestRows
{
    public static GroupRow Group(
        long id,
        string label,
        int listings = 12,
        bool isNoise = false,
        bool pinned = false) =>
        new(id, label, listings, 6, 4500, 6000, 3800, 0.55, 9, 1500, 72, isNoise, pinned, false, 0.8, 0.2, false);

    public static OpportunityRow Opportunity(
        long id,
        decimal marginPercent = 40m,
        long profitCents = 2500,
        double score = 80,
        long purchaseCents = 3000,
        double? daysToSell = 10,
        int sampleSize = 20,
        bool discovery = false) =>
        new(
            id,
            id,
            "Zelda Ocarina Of Time (N64)",
            Marketplaces.EbayKleinanzeigen,
            Marketplaces.Ebay,
            "Zelda Ocarina of Time N64",
            purchaseCents,
            10000,
            profitCents,
            marginPercent,
            80m,
            score,
            daysToSell,
            sampleSize,
            0.9,
            OpportunityStatus.Open,
            discovery,
            DateTimeOffset.UnixEpoch,
            "https://example.invalid",
            """{"breakdown":[{"Label":"Kaufpreis","cents":3000,"Explanation":"Was der Artikel im Einkauf kostet"}],"score":{"value":80,"components":[{"Label":"Marge","Points":30,"MaxPoints":35,"Explanation":"40 % vom Verkaufspreis"}]}}""");

    public static AdapterHealthSnapshot Health(string marketplace, AdapterHealthState state) =>
        new() { Marketplace = marketplace, State = state, LastError = state == AdapterHealthState.Blocked ? "403" : null };
}
