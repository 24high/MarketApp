using Marketwatch.Core.Domain;
using Marketwatch.Data.Conversion;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Marketwatch.Data.Configurations;

internal sealed class WatchConfiguration : IEntityTypeConfiguration<Watch>
{
    public void Configure(EntityTypeBuilder<Watch> builder)
    {
        builder.ToTable("watches");
        builder.HasKey(watch => watch.Id);

        builder.Property(watch => watch.SearchTerm).HasMaxLength(200).IsRequired();
        builder.Property(watch => watch.Category).HasMaxLength(100);
        builder.Property(watch => watch.Notes).HasMaxLength(2000);
        builder.Property(watch => watch.Currency).HasConversion<string>().HasMaxLength(8);

        builder.Property(watch => watch.ExcludedTerms)
            .HasConversion(JsonColumn.Converter<IReadOnlyList<string>>())
            .Metadata.SetValueComparer(JsonColumn.Comparer<IReadOnlyList<string>>());

        builder.Property(watch => watch.ConditionFilter)
            .HasConversion(JsonColumn.Converter<IReadOnlyList<Condition>>())
            .Metadata.SetValueComparer(JsonColumn.Comparer<IReadOnlyList<Condition>>());

        builder.Property(watch => watch.TargetMarketplaces)
            .HasConversion(JsonColumn.Converter<IReadOnlyList<string>>())
            .Metadata.SetValueComparer(JsonColumn.Comparer<IReadOnlyList<string>>());

        builder.HasIndex(watch => watch.IsActive);
        builder.HasIndex(watch => watch.SearchTerm);

        builder.Ignore(watch => watch.MinPrice);
        builder.Ignore(watch => watch.MaxPrice);
        builder.Ignore(watch => watch.NextDueAt);
    }
}
