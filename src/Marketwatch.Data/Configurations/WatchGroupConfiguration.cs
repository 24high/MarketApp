using Marketwatch.Core.Domain;
using Marketwatch.Data.Conversion;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class WatchGroupConfiguration : IEntityTypeConfiguration<WatchGroup>
{
    public void Configure(EntityTypeBuilder<WatchGroup> builder)
    {
        builder.ToTable("watch_groups");
        builder.HasKey(group => group.Id);

        builder.Property(group => group.Label).HasMaxLength(200).IsRequired();
        builder.Property(group => group.Slug).HasMaxLength(200).IsRequired();
        builder.Property(group => group.Origin).HasConversion<string>().HasMaxLength(16);

        builder.Property(group => group.MatchRules)
            .HasConversion(JsonColumn.Converter<MatchRules>())
            .Metadata.SetValueComparer(JsonColumn.Comparer<MatchRules>());

        builder.Property(group => group.Centroid)
            .HasConversion(JsonColumn.Converter<GroupCentroid>())
            .Metadata.SetValueComparer(JsonColumn.Comparer<GroupCentroid>());

        // Centroids carry token weights for a whole cluster and outgrow the default text length.
        builder.Property(group => group.Centroid).HasMaxLength(16384);
        builder.Property(group => group.MatchRules).HasMaxLength(8192);

        builder.HasOne(group => group.Watch)
            .WithMany(watch => watch.Groups)
            .HasForeignKey(group => group.WatchId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(group => new { group.WatchId, group.Slug }).IsUnique();
        builder.HasIndex(group => new { group.WatchId, group.IsNoise, group.SortOrder });
    }
}
