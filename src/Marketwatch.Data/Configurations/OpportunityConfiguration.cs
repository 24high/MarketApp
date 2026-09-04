using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class OpportunityConfiguration : IEntityTypeConfiguration<Opportunity>
{
    public void Configure(EntityTypeBuilder<Opportunity> builder)
    {
        builder.ToTable("opportunities");
        builder.HasKey(opportunity => opportunity.Id);

        builder.Property(opportunity => opportunity.ReferenceMarketplace).HasMaxLength(32).IsRequired();
        builder.Property(opportunity => opportunity.Currency).HasConversion<string>().HasMaxLength(8);
        builder.Property(opportunity => opportunity.ReferenceCondition).HasConversion<string>().HasMaxLength(16);
        builder.Property(opportunity => opportunity.Status).HasConversion<string>().HasMaxLength(16);

        // The complete breakdown of every fee and assumption, so the UI can unfold any number.
        builder.Property(opportunity => opportunity.CalculationJson).HasMaxLength(16384).IsRequired();

        builder.HasOne(opportunity => opportunity.BuyListing)
            .WithMany()
            .HasForeignKey(opportunity => opportunity.BuyListingId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(opportunity => opportunity.WatchGroup)
            .WithMany()
            .HasForeignKey(opportunity => opportunity.WatchGroupId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(opportunity => opportunity.ReferencePriceStatistics)
            .WithMany()
            .HasForeignKey(opportunity => opportunity.ReferencePriceStatisticsId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(opportunity => new { opportunity.IsDiscovery, opportunity.Status, opportunity.Score });
        builder.HasIndex(opportunity => opportunity.BuyListingId);
        builder.HasIndex(opportunity => opportunity.CreatedAt);

        builder.Ignore(opportunity => opportunity.MarginPercent);
        builder.Ignore(opportunity => opportunity.RoiPercent);
        builder.Ignore(opportunity => opportunity.ExpectedProfit);
        builder.Ignore(opportunity => opportunity.PurchaseCost);
        builder.Ignore(opportunity => opportunity.ProfitPerCapitalPerDay);
    }
}
