using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class GroupLinkConfiguration : IEntityTypeConfiguration<GroupLink>
{
    public void Configure(EntityTypeBuilder<GroupLink> builder)
    {
        builder.ToTable("group_links");
        builder.HasKey(link => link.Id);

        builder.Property(link => link.Status).HasConversion<string>().HasMaxLength(16);

        builder.HasOne(link => link.GroupA)
            .WithMany()
            .HasForeignKey(link => link.GroupAId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(link => link.GroupB)
            .WithMany()
            .HasForeignKey(link => link.GroupBId)
            .OnDelete(DeleteBehavior.Cascade);

        // One link per pair, in one direction only.
        builder.HasIndex(link => new { link.GroupAId, link.GroupBId }).IsUnique();
        builder.HasIndex(link => link.Status);
    }
}
