using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class ShippingTariffConfiguration : IEntityTypeConfiguration<ShippingTariff>
{
    public void Configure(EntityTypeBuilder<ShippingTariff> builder)
    {
        builder.ToTable("shipping_tariffs");
        builder.HasKey(tariff => tariff.Id);

        builder.Property(tariff => tariff.Carrier).HasMaxLength(32).IsRequired();
        builder.Property(tariff => tariff.Name).HasMaxLength(64).IsRequired();
        builder.Property(tariff => tariff.Currency).HasConversion<string>().HasMaxLength(8);

        builder.HasIndex(tariff => new { tariff.Carrier, tariff.Name }).IsUnique();
        builder.HasIndex(tariff => tariff.MaxWeightGrams);

        builder.Ignore(tariff => tariff.Price);
    }
}
