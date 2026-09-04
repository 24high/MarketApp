using FluentAssertions;
using Marketwatch.Adapters.Health;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Marketwatch.Adapters.Tests.Health;

public sealed class AdapterHealthMonitorTests
{
    private static readonly DateTimeOffset Start = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    private static (AdapterHealthMonitor Monitor, ManualTimeProvider Time) Create(
        Action<MarketwatchOptions>? configure = null)
    {
        MarketwatchOptions options = new();
        configure?.Invoke(options);

        ManualTimeProvider time = new(Start);
        return (new AdapterHealthMonitor(time, Options.Create(options), NullLogger<AdapterHealthMonitor>.Instance), time);
    }

    [Fact]
    public void A_blocked_marketplace_is_paused_instead_of_retried_harder()
    {
        (AdapterHealthMonitor monitor, ManualTimeProvider time) = Create();

        monitor.ReportFailure("ebay", "403 Forbidden", blocked: true);

        AdapterHealthSnapshot snapshot = monitor.GetSnapshot("ebay");
        snapshot.State.Should().Be(AdapterHealthState.Blocked);
        snapshot.PausedUntil.Should().Be(Start.AddMinutes(15));
        monitor.IsAvailable("ebay").Should().BeFalse();

        time.Advance(TimeSpan.FromMinutes(16));

        // After the cooldown the adapter may try again, but stays degraded until something succeeds.
        monitor.IsAvailable("ebay").Should().BeTrue();
        monitor.GetSnapshot("ebay").State.Should().Be(AdapterHealthState.Degraded);
    }

    [Fact]
    public void Repeated_ordinary_failures_open_the_circuit_as_well()
    {
        (AdapterHealthMonitor monitor, _) = Create();

        for (int attempt = 0; attempt < 5; attempt++)
        {
            monitor.ReportFailure("vinted", "timeout", blocked: false);
        }

        monitor.GetSnapshot("vinted").State.Should().Be(AdapterHealthState.Blocked);
    }

    [Fact]
    public void A_collapsing_result_count_is_reported_as_degraded_not_as_an_empty_market()
    {
        (AdapterHealthMonitor monitor, _) = Create();

        monitor.ReportSuccess("kleinanzeigen", 120);
        monitor.ReportSuccess("kleinanzeigen", 3);

        AdapterHealthSnapshot snapshot = monitor.GetSnapshot("kleinanzeigen");
        snapshot.State.Should().Be(AdapterHealthState.Degraded);
        snapshot.HasResultDropWarning.Should().BeTrue();
    }

    [Fact]
    public void A_stable_result_count_keeps_the_adapter_healthy()
    {
        (AdapterHealthMonitor monitor, _) = Create();

        monitor.ReportSuccess("kleinanzeigen", 120);
        monitor.ReportSuccess("kleinanzeigen", 110);

        monitor.GetSnapshot("kleinanzeigen").State.Should().Be(AdapterHealthState.Healthy);
        monitor.GetSnapshot("kleinanzeigen").HasResultDropWarning.Should().BeFalse();
    }

    [Fact]
    public void A_success_clears_an_earlier_failure_streak()
    {
        (AdapterHealthMonitor monitor, _) = Create();

        monitor.ReportFailure("hood", "timeout", blocked: false);
        monitor.ReportSuccess("hood", 42);

        AdapterHealthSnapshot snapshot = monitor.GetSnapshot("hood");
        snapshot.ConsecutiveFailures.Should().Be(0);
        snapshot.State.Should().Be(AdapterHealthState.Healthy);
        snapshot.LastError.Should().BeNull();
    }

    [Fact]
    public void A_disabled_adapter_stays_unavailable_regardless_of_time()
    {
        (AdapterHealthMonitor monitor, ManualTimeProvider time) = Create();

        monitor.SetDisabled("amazon", true, "no credentials configured");
        time.Advance(TimeSpan.FromHours(5));

        monitor.IsAvailable("amazon").Should().BeFalse();
        monitor.GetSnapshot("amazon").LastError.Should().Be("no credentials configured");
    }
}
