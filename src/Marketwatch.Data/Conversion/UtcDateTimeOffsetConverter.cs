using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Marketwatch.Data.Conversion;

/// <summary>
/// Stores every timestamp as a UTC <see cref="DateTime"/> and reads it back as a
/// <see cref="DateTimeOffset"/> in UTC.
/// <para>
/// This is not a formatting preference. The SQLite provider cannot translate comparisons on
/// <see cref="DateTimeOffset"/> columns, so a query like "auctions ending in the next ten minutes"
/// would silently fall back to loading the whole table and filtering in memory — or, as it did here,
/// fail outright. Mapped to a UTC <see cref="DateTime"/> the comparison translates into SQL and stays
/// index-friendly, while the domain keeps working with offsets.
/// </para>
/// </summary>
internal sealed class UtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset, DateTime>
{
    public UtcDateTimeOffsetConverter()
        : base(
            value => value.ToUniversalTime().UtcDateTime,
            value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)))
    {
    }
}
