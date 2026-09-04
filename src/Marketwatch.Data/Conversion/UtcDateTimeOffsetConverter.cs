using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Marketwatch.Data.Conversion;

/// <summary>
/// Forces every timestamp to UTC on the way in and out. Auction end times decide whether a listing
/// counts as sold, so a value that silently carries a local offset is a correctness problem, not a
/// formatting detail.
/// </summary>
internal sealed class UtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset, DateTimeOffset>
{
    public UtcDateTimeOffsetConverter()
        : base(
            value => value.ToUniversalTime(),
            value => value.ToUniversalTime())
    {
    }
}
