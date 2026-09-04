using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Services.Crawling;
using Xunit;

namespace Marketwatch.Services.Tests;

public sealed class CrawlQueueTests
{
    private static readonly CrawlWorkItem Job = new(1, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled);

    [Fact]
    public async Task The_same_job_is_not_queued_twice()
    {
        // Found in the first live run: a long crawl was re-queued on every scheduler tick, and the
        // parallel runs collided on the unique (marketplace, external id) index.
        CrawlQueue queue = new();

        (await queue.EnqueueAsync(Job, CancellationToken.None)).Should().BeTrue();
        (await queue.EnqueueAsync(Job, CancellationToken.None)).Should().BeFalse();

        queue.TotalPendingCount.Should().Be(1);
    }

    [Fact]
    public async Task After_release_the_watch_can_be_scheduled_again()
    {
        CrawlQueue queue = new();

        await queue.EnqueueAsync(Job, CancellationToken.None);
        queue.Release(Job);

        (await queue.EnqueueAsync(Job, CancellationToken.None)).Should().BeTrue();
    }

    [Fact]
    public async Task Different_marketplaces_of_one_watch_run_independently()
    {
        CrawlQueue queue = new();

        (await queue.EnqueueAsync(Job, CancellationToken.None)).Should().BeTrue();
        (await queue.EnqueueAsync(
            new CrawlWorkItem(1, Marketplaces.Ebay, CrawlTrigger.Scheduled),
            CancellationToken.None)).Should().BeTrue();

        queue.PendingCount(Marketplaces.EbayKleinanzeigen).Should().Be(1);
        queue.PendingCount(Marketplaces.Ebay).Should().Be(1);
    }

    [Fact]
    public async Task A_queued_job_is_reported_as_queued()
    {
        CrawlQueue queue = new();

        queue.IsQueued(Job).Should().BeFalse();
        await queue.EnqueueAsync(Job, CancellationToken.None);
        queue.IsQueued(Job).Should().BeTrue();
    }
}
