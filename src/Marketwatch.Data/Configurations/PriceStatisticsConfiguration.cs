using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class PriceStatisticsConfiguration : IEntityTypeConfiguration<PriceStatistics>
{
    public void Configure(EntityTypeBuilder<PriceStatistics> builder)
    {
        builder.ToTable("price_stats");
        builder.HasKey(statistics => statistics.Id);

        builder.Property(statistics => statistics.Marketplace).HasMaxLength(32);
        builder.Property(statistics => statistics.Currency).HasConversion<string>().HasMaxLength(8);
        builder.Property(statistics => statistics.Condition).HasConversion<string>().HasMaxLength(16);
        builder.Property(statistics => statistics.Window).HasConversion<string>().HasMaxLength(16);
        builder.Property(statistics => statistics.SampleKind).HasConversion<string>().HasMaxLength(16);

        builder.HasOne(statistics => statistics.WatchGroup)
            .WithMany()
            .HasForeignKey(statistics => statistics.WatchGroupId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(statistics => statistics.Product)
            .WithMany()
            .HasForeignKey(statistics => statistics.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(statistics => statistics.Watch)
            .WithMany()
            .HasForeignKey(statistics => statistics.WatchId)
            .OnDelete(DeleteBehavior.Cascade);

        // One snapshot per scope, marketplace, condition, window, sample kind and day. Without the
        // unique key a re-run would duplicate the day and bend every trend line.
        builder.HasIndex(statistics => new
        {
            statistics.WatchGroupId,
            statistics.ProductId,
            statistics.WatchId,
            statistics.Marketplace,
            statistics.Condition,
            statistics.Window,
            statistics.SampleKind,
            statistics.IncludesShipping,
            statistics.SnapshotDate,
        })
        .IsUnique()
        .HasDatabaseName("ix_price_stats_snapshot");

        builder.HasIndex(statistics => new { statistics.WatchGroupId, statistics.ComputedAt });

        builder.Ignore(statistics => statistics.Median);
        builder.Ignore(statistics => statistics.TrimmedMean);
        builder.Ignore(statistics => statistics.LowerQuartileMedian);
    }
}
