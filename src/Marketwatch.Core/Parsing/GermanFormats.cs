using System.Globalization;
using System.Text.RegularExpressions;
using Marketwatch.Core.Domain;

namespace Marketwatch.Core.Parsing;

/// <summary>
/// Parsing of the German formats the marketplaces render: prices like "1.234,56 €", relative dates like
/// "Heute, 14:22" and condition labels like "Sehr Gut". Pure functions, so every quirk found in a real
/// page can be pinned down by a unit test instead of being debugged through the network.
/// </summary>
public static partial class GermanFormats
{
    private static readonly TimeZoneInfo GermanTimeZone = ResolveGermanTimeZone();

    // Marketplaces write the currency on either side: Kleinanzeigen renders "35 € VB", eBay "EUR 89,00".
    [GeneratedRegex(
        @"(?<prefix>€|EUR|CHF)?\s*(?<value>\d{1,3}(?:\.\d{3})*(?:,\d{1,2})?|\d+(?:,\d{1,2})?)\s*(?<suffix>€|EUR|CHF)?",
        RegexOptions.CultureInvariant)]
    private static partial Regex PriceRegex();

    [GeneratedRegex(@"^\s*(?<day>\d{1,2})\.(?<month>\d{1,2})\.(?<year>\d{4})\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteDateRegex();

    [GeneratedRegex(@"(?<label>Heute|Gestern)[,\s]+(?<hour>\d{1,2}):(?<minute>\d{2})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RelativeDateRegex();

    [GeneratedRegex(@"(?<postal>\b\d{5}\b)\s+(?<city>[^|<]{2,60})", RegexOptions.CultureInvariant)]
    private static partial Regex GermanLocationRegex();

    /// <summary>
    /// Reads the first monetary amount from a text fragment and returns it in cents.
    /// Returns <see langword="null"/> for "VB" without a number, "Zu verschenken" or any text without a
    /// price — an unknown price must never silently become zero.
    /// </summary>
    public static long? TryParsePriceCents(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        Match match = PriceRegex().Match(text);

        // A bare number is not a price: "3" in a result row is the image count, not three euros.
        while (match.Success && !match.Groups["prefix"].Success && !match.Groups["suffix"].Success)
        {
            match = match.NextMatch();
        }

        if (!match.Success)
        {
            return null;
        }

        string value = match.Groups["value"].Value.Replace(".", string.Empty, StringComparison.Ordinal);
        string[] parts = value.Split(',');

        if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long euros))
        {
            return null;
        }

        long cents = 0;
        if (parts.Length > 1)
        {
            string fraction = parts[1].PadRight(2, '0')[..2];
            if (!long.TryParse(fraction, NumberStyles.Integer, CultureInfo.InvariantCulture, out cents))
            {
                return null;
            }
        }

        return (euros * 100) + cents;
    }

    /// <summary>True when the price is stated as negotiable ("VB", "Verhandlungsbasis").</summary>
    public static bool IsNegotiable(string? text) =>
        text is not null
        && (text.Contains("VB", StringComparison.Ordinal)
            || text.Contains("Verhandlungsbasis", StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the item is given away, which is a price of zero rather than an unknown price.</summary>
    public static bool IsGiveaway(string? text) =>
        text is not null && text.Contains("Zu verschenken", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Parses "Heute, 14:22", "Gestern, 09:05" and "04.09.2026" into an absolute instant.
    /// Marketplaces render these in German local time; interpreting them as UTC would shift auction and
    /// publication times by up to two hours and corrupt every duration derived from them.
    /// </summary>
    public static DateTimeOffset? TryParseListingDate(string? text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        DateTimeOffset localNow = TimeZoneInfo.ConvertTime(now, GermanTimeZone);

        Match relative = RelativeDateRegex().Match(text);
        if (relative.Success)
        {
            int hour = int.Parse(relative.Groups["hour"].Value, CultureInfo.InvariantCulture);
            int minute = int.Parse(relative.Groups["minute"].Value, CultureInfo.InvariantCulture);
            if (hour > 23 || minute > 59)
            {
                return null;
            }

            DateTime day = relative.Groups["label"].Value.StartsWith("Gestern", StringComparison.OrdinalIgnoreCase)
                ? localNow.Date.AddDays(-1)
                : localNow.Date;

            return ToUtc(day.AddHours(hour).AddMinutes(minute));
        }

        Match absolute = AbsoluteDateRegex().Match(text.Trim());
        if (absolute.Success)
        {
            int day = int.Parse(absolute.Groups["day"].Value, CultureInfo.InvariantCulture);
            int month = int.Parse(absolute.Groups["month"].Value, CultureInfo.InvariantCulture);
            int year = int.Parse(absolute.Groups["year"].Value, CultureInfo.InvariantCulture);

            if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
            {
                return null;
            }

            return ToUtc(new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified));
        }

        return null;
    }

    /// <summary>Splits "64720 Michelstadt" into postal code and city.</summary>
    public static (string? PostalCode, string? City) TryParseGermanLocation(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, null);
        }

        Match match = GermanLocationRegex().Match(text);
        return match.Success
            ? (match.Groups["postal"].Value, match.Groups["city"].Value.Trim())
            : (null, text.Trim());
    }

    /// <summary>
    /// Maps a marketplace condition label onto the internal scale. "Sehr Gut" is deliberately mapped to
    /// <see cref="Condition.LikeNew"/> and "Gut" to <see cref="Condition.Used"/>: sellers grade
    /// optimistically, and treating "gut" as nearly new would systematically overstate reference prices.
    /// Unknown labels stay <see cref="Condition.Unknown"/> instead of being guessed.
    /// </summary>
    public static Condition ParseCondition(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return Condition.Unknown;
        }

        string normalized = label.Trim().ToLowerInvariant();

        return normalized switch
        {
            "neu" or "neu & ovp" or "neuwertig, ovp" or "brandneu" => Condition.New,
            "sehr gut" or "neuwertig" or "wie neu" => Condition.LikeNew,
            "gut" or "gebraucht" or "in ordnung" or "akzeptabel" => Condition.Used,
            "defekt" or "beschädigt" or "reparaturbedürftig" => Condition.Defective,
            "ersatzteile" or "bastler" or "bastlerware" => Condition.ForParts,
            _ => Condition.Unknown,
        };
    }

    private static DateTimeOffset ToUtc(DateTime germanLocalTime)
    {
        TimeSpan offset = GermanTimeZone.GetUtcOffset(germanLocalTime);
        return new DateTimeOffset(germanLocalTime, offset).ToUniversalTime();
    }

    private static TimeZoneInfo ResolveGermanTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        }
        catch (TimeZoneNotFoundException)
        {
            // Windows without ICU time zone data.
            return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
        }
    }
}
