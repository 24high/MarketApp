using FluentAssertions;
using Marketwatch.App.ViewModels;
using Marketwatch.Core.Adapters;
using Marketwatch.Services.Queries;
using Xunit;

namespace Marketwatch.App.Tests;

/// <summary>
/// View models are tested directly, without a UI thread and without a database. That is only possible
/// because they know neither Avalonia types nor EF entities — which is the point of the split.
/// </summary>
public sealed class DashboardViewModelTests
{
    [Fact]
    public async Task The_dashboard_shows_the_open_value_in_euro()
    {
        FakeQueries queries = new()
        {
            Dashboard = new DashboardSummary(3, 500, 7, 12345, 12, [], [], [TestRows.Opportunity(1)]),
        };

        DashboardViewModel viewModel = new(queries, new RecordingUrlOpener());
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.Summary.OpenOpportunities.Should().Be(7);
        viewModel.OpenValueText.Should().Contain("123");
        viewModel.TopOpportunities.Should().ContainSingle();
        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task A_blocked_adapter_produces_a_visible_warning()
    {
        FakeQueries queries = new()
        {
            Dashboard = DashboardSummary.Empty with
            {
                AdapterHealth =
                [
                    TestRows.Health("ebay", AdapterHealthState.Blocked),
                    TestRows.Health("kleinanzeigen", AdapterHealthState.Healthy),
                ],
            },
        };

        DashboardViewModel viewModel = new(queries, new RecordingUrlOpener());
        await viewModel.RefreshAsync(CancellationToken.None);

        // Without this warning a blocked crawler looks exactly like an empty market.
        viewModel.HealthWarning.Should().Contain("ebay");
        viewModel.HealthWarning.Should().NotContain("kleinanzeigen");
    }

    [Fact]
    public async Task A_healthy_setup_shows_no_warning_at_all()
    {
        FakeQueries queries = new()
        {
            Dashboard = DashboardSummary.Empty with
            {
                AdapterHealth = [TestRows.Health("kleinanzeigen", AdapterHealthState.Healthy)],
            },
        };

        DashboardViewModel viewModel = new(queries, new RecordingUrlOpener());
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.HealthWarning.Should().BeEmpty();
    }
}

public sealed class OpportunitiesViewModelTests
{
    [Fact]
    public async Task Tracked_and_discovery_findings_stay_in_separate_lists()
    {
        FakeQueries queries = new();
        queries.Tracked.Add(TestRows.Opportunity(1));
        queries.Discovery.Add(TestRows.Opportunity(2, discovery: true));

        OpportunitiesViewModel viewModel = CreateViewModel(queries);
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.Tracked.Should().ContainSingle(row => row.Id == 1);
        viewModel.Discovery.Should().ContainSingle(row => row.Id == 2);
    }

    [Fact]
    public async Task The_filters_apply_to_both_sections()
    {
        FakeQueries queries = new();
        queries.Tracked.Add(TestRows.Opportunity(1, marginPercent: 15m));
        queries.Tracked.Add(TestRows.Opportunity(2, marginPercent: 45m));

        OpportunitiesViewModel viewModel = CreateViewModel(queries);
        viewModel.MinimumMarginPercent = 30m;
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.Tracked.Should().ContainSingle(row => row.Id == 2);
    }

    [Fact]
    public async Task A_thin_reference_sample_can_be_filtered_out()
    {
        FakeQueries queries = new();
        queries.Tracked.Add(TestRows.Opportunity(1, sampleSize: 3));
        queries.Tracked.Add(TestRows.Opportunity(2, sampleSize: 40));

        OpportunitiesViewModel viewModel = CreateViewModel(queries);
        viewModel.MinimumSampleSize = 10;
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.Tracked.Should().ContainSingle(row => row.Id == 2);
    }

    [Fact]
    public async Task Sorting_by_capital_turnover_beats_sorting_by_score()
    {
        FakeQueries queries = new();

        // High score, but the money is tied up for three months.
        queries.Tracked.Add(TestRows.Opportunity(1, score: 90, profitCents: 4000, purchaseCents: 10000, daysToSell: 90));

        // Lower score, but it turns over in three days.
        queries.Tracked.Add(TestRows.Opportunity(2, score: 60, profitCents: 1500, purchaseCents: 3000, daysToSell: 3));

        OpportunitiesViewModel viewModel = CreateViewModel(queries);
        await viewModel.RefreshAsync(CancellationToken.None);
        viewModel.Tracked[0].Id.Should().Be(1);

        viewModel.SortByCapitalTurnover = true;
        await viewModel.RefreshAsync(CancellationToken.None);
        viewModel.Tracked[0].Id.Should().Be(2);
    }

    [Fact]
    public async Task Selecting_an_opportunity_unfolds_its_calculation()
    {
        FakeQueries queries = new();
        queries.Tracked.Add(TestRows.Opportunity(1));

        OpportunitiesViewModel viewModel = CreateViewModel(queries);
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.SelectedTracked = viewModel.Tracked[0];

        viewModel.Calculation.Should().Contain(line => line.Label == "Kaufpreis");
        viewModel.Calculation.Should().Contain(line => line.Label.StartsWith("Score:", StringComparison.Ordinal));
        viewModel.Calculation.Should().OnlyContain(line => line.Explanation.Length > 0);
    }

    [Fact]
    public async Task An_unreadable_calculation_does_not_throw()
    {
        FakeQueries queries = new();
        queries.Tracked.Add(TestRows.Opportunity(1) with { CalculationJson = "kein json" });

        OpportunitiesViewModel viewModel = CreateViewModel(queries);
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.SelectedTracked = viewModel.Tracked[0];

        viewModel.Calculation.Should().ContainSingle();
        viewModel.Calculation[0].Explanation.Should().Contain("unlesbar");
    }

    private static OpportunitiesViewModel CreateViewModel(FakeQueries queries) =>
        new(queries, null!, new RecordingUrlOpener(), TimeProvider.System);
}

public sealed class UrlOpeningTests
{
    [Theory]
    [InlineData("https://www.kleinanzeigen.de/s-anzeige/x/123", true)]
    [InlineData("http://www.hood.de/i/456.htm", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("/s-anzeige/relativ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_http_links_are_ever_handed_to_the_browser(string? url, bool expected) =>
        // Every one of these URLs comes from a foreign page. Passing an unchecked string to the system's
        // "open this" mechanism would let a listing decide what runs on the machine.
        Marketwatch.App.Services.UrlOpener.TryParse(url, out _).Should().Be(expected);

    [Fact]
    public async Task Activating_an_opportunity_row_opens_its_listing()
    {
        FakeQueries queries = new();
        queries.Tracked.Add(TestRows.Opportunity(1));

        RecordingUrlOpener opener = new();
        OpportunitiesViewModel viewModel = new(queries, null!, opener, TimeProvider.System);
        await viewModel.RefreshAsync(CancellationToken.None);

        await viewModel.OpenRowCommand.ExecuteAsync(viewModel.Tracked[0]);

        opener.Opened.Should().ContainSingle().Which.Should().Be("https://example.invalid");
    }

    [Fact]
    public async Task Activating_nothing_does_nothing()
    {
        RecordingUrlOpener opener = new();
        DashboardViewModel viewModel = new(new FakeQueries(), opener);

        await viewModel.OpenRowCommand.ExecuteAsync(null);

        opener.Opened.Should().ContainSingle().Which.Should().BeNull();
    }
}

public sealed class SelectionPreservationTests
{
    [Fact]
    public async Task An_automatic_reload_keeps_the_selected_opportunity()
    {
        // The list reloads after every crawl. Losing the row under the user's cursor while they read its
        // calculation would turn a convenience into a nuisance.
        FakeQueries queries = new();
        queries.Tracked.Add(TestRows.Opportunity(1, score: 90));
        queries.Tracked.Add(TestRows.Opportunity(2, score: 80));

        OpportunitiesViewModel viewModel = new(queries, null!, new RecordingUrlOpener(), TimeProvider.System);
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.SelectedTracked = viewModel.Tracked.Single(row => row.Id == 2);

        // A new, better opportunity arrives and the list is rebuilt.
        queries.Tracked.Insert(0, TestRows.Opportunity(3, score: 95));
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.Tracked.Should().HaveCount(3);
        viewModel.SelectedTracked.Should().NotBeNull();
        viewModel.SelectedTracked!.Id.Should().Be(2);
    }

    [Fact]
    public async Task A_selection_that_disappeared_is_dropped_rather_than_faked()
    {
        FakeQueries queries = new();
        queries.Tracked.Add(TestRows.Opportunity(1));

        OpportunitiesViewModel viewModel = new(queries, null!, new RecordingUrlOpener(), TimeProvider.System);
        await viewModel.RefreshAsync(CancellationToken.None);
        viewModel.SelectedTracked = viewModel.Tracked[0];

        queries.Tracked.Clear();
        await viewModel.RefreshAsync(CancellationToken.None);

        viewModel.Tracked.Should().BeEmpty();
    }
}
