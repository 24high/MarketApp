using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class CrawlRunConfiguration : IEntityTypeConfiguration<CrawlRun>
{
    public void Configure(EntityTypeBuilder<CrawlRun> builder)
    {
        builder.ToTable("crawl_runs");
        builder.HasKey(run => run.Id);

        builder.Property(run => run.Marketplace).HasMaxLength(32).IsRequired();
        builder.Property(run => run.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(run => run.ErrorMessage).HasMaxLength(2000);

        builder.HasOne(run => run.Watch)
            .WithMany()
            .HasForeignKey(run => run.WatchId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(run => new { run.Marketplace, run.StartedAt });
        builder.HasIndex(run => new { run.WatchId, run.StartedAt });

        builder.Ignore(run => run.Duration);
    }
}
