using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class ListingConfiguration : IEntityTypeConfiguration<Listing>
{
    public void Configure(EntityTypeBuilder<Listing> builder)
    {
        builder.ToTable("listings");
        builder.HasKey(listing => listing.Id);

        builder.Property(listing => listing.Marketplace).HasMaxLength(32).IsRequired();
        builder.Property(listing => listing.ExternalId).HasMaxLength(128).IsRequired();
        builder.Property(listing => listing.Title).HasMaxLength(400).IsRequired();
        builder.Property(listing => listing.Url).HasMaxLength(1024).IsRequired();
        builder.Property(listing => listing.SellerId).HasMaxLength(128);
        builder.Property(listing => listing.Location).HasMaxLength(200);
        builder.Property(listing => listing.PostalCode).HasMaxLength(16);
        builder.Property(listing => listing.CountryCode).HasMaxLength(2);

        // The raw payload is kept so a parsing fix can be replayed without hitting the marketplace again.
        builder.Property(listing => listing.RawJson).HasMaxLength(65536);

        builder.Property(listing => listing.Currency).HasConversion<string>().HasMaxLength(8);
        builder.Property(listing => listing.Condition).HasConversion<string>().HasMaxLength(16);
        builder.Property(listing => listing.ListingType).HasConversion<string>().HasMaxLength(16);
        builder.Property(listing => listing.SellerType).HasConversion<string>().HasMaxLength(16);
        builder.Property(listing => listing.Outcome).HasConversion<string>().HasMaxLength(16);
        builder.Property(listing => listing.OutcomeConfidence).HasConversion<string>().HasMaxLength(16);
        builder.Property(listing => listing.OutcomeReason).HasConversion<string>().HasMaxLength(40);

        builder.HasOne(listing => listing.Watch)
            .WithMany(watch => watch.Listings)
            .HasForeignKey(listing => listing.WatchId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(listing => listing.WatchGroup)
            .WithMany(group => group.Listings)
            .HasForeignKey(listing => listing.WatchGroupId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(listing => listing.Product)
            .WithMany(product => product.Listings)
            .HasForeignKey(listing => listing.ProductId)
            .OnDelete(DeleteBehavior.SetNull);

        // A re-listing points back at its unsold predecessor; deleting the predecessor must not cascade.
        builder.HasOne(listing => listing.RelistedFrom)
            .WithMany()
            .HasForeignKey(listing => listing.RelistedFromListingId)
            .OnDelete(DeleteBehavior.SetNull);

        // One offer exists exactly once per marketplace; every crawl upserts on this key.
        builder.HasIndex(listing => new { listing.Marketplace, listing.ExternalId }).IsUnique();

        // The query behind every group statistic.
        builder.HasIndex(listing => new { listing.WatchGroupId, listing.Condition, listing.LastSeenAt });

        // Auction follow-up: which listings end within the next few minutes.
        builder.HasIndex(listing => listing.ScheduledEndAt);

        builder.HasIndex(listing => new { listing.WatchId, listing.LastSeenAt });
        builder.HasIndex(listing => new { listing.Marketplace, listing.Outcome });

        builder.Ignore(listing => listing.Price);
        builder.Ignore(listing => listing.ShippingCost);
        builder.Ignore(listing => listing.EffectivePrice);
        builder.Ignore(listing => listing.ObservedDuration);
    }
}
