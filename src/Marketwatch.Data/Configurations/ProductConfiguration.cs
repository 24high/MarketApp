using Marketwatch.Data.Conversion;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products");
        builder.HasKey(product => product.Id);

        builder.Property(product => product.NormalizedTitle).HasMaxLength(400).IsRequired();
        builder.Property(product => product.Ean).HasMaxLength(14);
        builder.Property(product => product.Asin).HasMaxLength(10);
        builder.Property(product => product.Isbn).HasMaxLength(13);
        builder.Property(product => product.Mpn).HasMaxLength(64);
        builder.Property(product => product.Brand).HasMaxLength(100);
        builder.Property(product => product.Model).HasMaxLength(100);
        builder.Property(product => product.Category).HasMaxLength(100);

        builder.Property(product => product.Attributes)
            .HasConversion(JsonColumn.Converter<IReadOnlyDictionary<string, string>>())
            .HasMaxLength(4096)
            .Metadata.SetValueComparer(JsonColumn.Comparer<IReadOnlyDictionary<string, string>>());

        builder.HasOne(product => product.WatchGroup)
            .WithMany(group => group.Products)
            .HasForeignKey(product => product.WatchGroupId)
            .OnDelete(DeleteBehavior.SetNull);

        // Identifier lookups are the most reliable matching path and therefore the hottest query.
        builder.HasIndex(product => product.Ean);
        builder.HasIndex(product => product.Asin);
        builder.HasIndex(product => product.Isbn);
        builder.HasIndex(product => product.NormalizedTitle);
    }
}
