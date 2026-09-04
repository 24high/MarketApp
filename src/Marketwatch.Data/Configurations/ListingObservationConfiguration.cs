using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class ListingObservationConfiguration : IEntityTypeConfiguration<ListingObservation>
{
    public void Configure(EntityTypeBuilder<ListingObservation> builder)
    {
        builder.ToTable("listing_observations");
        builder.HasKey(observation => observation.Id);

        builder.HasOne(observation => observation.Listing)
            .WithMany(listing => listing.Observations)
            .HasForeignKey(observation => observation.ListingId)
            .OnDelete(DeleteBehavior.Cascade);

        // This table grows fastest of all; without the composite index the disappearance check
        // degenerates into a full scan within weeks.
        builder.HasIndex(observation => new { observation.ListingId, observation.ObservedAt });
        builder.HasIndex(observation => observation.ObservedAt);
    }
}
