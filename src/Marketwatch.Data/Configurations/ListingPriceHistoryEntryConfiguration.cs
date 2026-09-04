using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class ListingPriceHistoryEntryConfiguration : IEntityTypeConfiguration<ListingPriceHistoryEntry>
{
    public void Configure(EntityTypeBuilder<ListingPriceHistoryEntry> builder)
    {
        builder.ToTable("listing_price_history");
        builder.HasKey(entry => entry.Id);

        builder.Property(entry => entry.Currency).HasConversion<string>().HasMaxLength(8);

        builder.HasOne(entry => entry.Listing)
            .WithMany(listing => listing.PriceHistory)
            .HasForeignKey(entry => entry.ListingId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(entry => new { entry.ListingId, entry.ObservedAt });

        builder.Ignore(entry => entry.Price);
    }
}
