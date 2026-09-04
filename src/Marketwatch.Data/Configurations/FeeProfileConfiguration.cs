using Marketwatch.Data.Conversion;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class FeeProfileConfiguration : IEntityTypeConfiguration<FeeProfile>
{
    public void Configure(EntityTypeBuilder<FeeProfile> builder)
    {
        builder.ToTable("fee_profiles");
        builder.HasKey(profile => profile.Id);

        builder.Property(profile => profile.Marketplace).HasMaxLength(32).IsRequired();
        builder.Property(profile => profile.Name).HasMaxLength(100).IsRequired();
        builder.Property(profile => profile.Notes).HasMaxLength(2000);
        builder.Property(profile => profile.DefaultShippingCarrier).HasMaxLength(32);
        builder.Property(profile => profile.Currency).HasConversion<string>().HasMaxLength(8);
        builder.Property(profile => profile.TaxationMode).HasConversion<string>().HasMaxLength(16);

        builder.Property(profile => profile.CategoryCommissionOverrides)
            .HasConversion(JsonColumn.Converter<IReadOnlyDictionary<string, int>>())
            .HasMaxLength(4096)
            .Metadata.SetValueComparer(JsonColumn.Comparer<IReadOnlyDictionary<string, int>>());

        builder.HasIndex(profile => new { profile.Marketplace, profile.Name }).IsUnique();

        builder.Ignore(profile => profile.CommissionPercent);
        builder.Ignore(profile => profile.PaymentPercent);
        builder.Ignore(profile => profile.ReturnRatePercent);
        builder.Ignore(profile => profile.VatPercent);
        builder.Ignore(profile => profile.FixedFee);
        builder.Ignore(profile => profile.Packaging);
    }
}
