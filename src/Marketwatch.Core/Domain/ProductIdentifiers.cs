using System.Diagnostics.CodeAnalysis;

namespace Marketwatch.Core.Domain;

/// <summary>
/// Strong product identifiers extracted from a listing. Whenever one of these is present it outranks
/// every title heuristic: two listings sharing an EAN are the same product, whatever their titles say.
/// </summary>
public sealed record ProductIdentifiers
{
    public static readonly ProductIdentifiers Empty = new();

    /// <summary>EAN/GTIN, digits only.</summary>
    public string? Ean { get; init; }

    /// <summary>Amazon Standard Identification Number, ten characters.</summary>
    public string? Asin { get; init; }

    /// <summary>ISBN-10 or ISBN-13, digits and a possible trailing X.</summary>
    public string? Isbn { get; init; }

    /// <summary>Manufacturer part number, as printed by the seller.</summary>
    public string? Mpn { get; init; }

    public bool HasAny => Ean is not null || Asin is not null || Isbn is not null || Mpn is not null;

    /// <summary>
    /// Returns the identifiers in the order of their reliability, so callers can match on the strongest
    /// available signal first.
    /// </summary>
    public IEnumerable<(string Kind, string Value)> InPriorityOrder()
    {
        if (Ean is not null)
        {
            yield return ("ean", Ean);
        }

        if (Isbn is not null)
        {
            yield return ("isbn", Isbn);
        }

        if (Asin is not null)
        {
            yield return ("asin", Asin);
        }

        if (Mpn is not null)
        {
            yield return ("mpn", Mpn);
        }
    }

    /// <summary>Normalises casing and separators; returns <see cref="Empty"/> when nothing survives.</summary>
    public ProductIdentifiers Normalized() => new()
    {
        Ean = NormalizeDigits(Ean, 8, 14),
        Isbn = NormalizeIsbn(Isbn),
        Asin = NormalizeAsin(Asin),
        Mpn = NormalizeFreeForm(Mpn),
    };

    private static string? NormalizeFreeForm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim().ToUpperInvariant();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string? NormalizeDigits(string? value, int minLength, int maxLength)
    {
        if (!TryKeep(value, char.IsAsciiDigit, out string? digits))
        {
            return null;
        }

        return digits.Length >= minLength && digits.Length <= maxLength ? digits : null;
    }

    private static string? NormalizeIsbn(string? value)
    {
        if (!TryKeep(value, c => char.IsAsciiDigit(c) || c is 'X' or 'x', out string? cleaned))
        {
            return null;
        }

        cleaned = cleaned.ToUpperInvariant();
        return cleaned.Length is 10 or 13 ? cleaned : null;
    }

    private static string? NormalizeAsin(string? value)
    {
        if (!TryKeep(value, char.IsAsciiLetterOrDigit, out string? cleaned))
        {
            return null;
        }

        cleaned = cleaned.ToUpperInvariant();
        return cleaned.Length == 10 ? cleaned : null;
    }

    private static bool TryKeep(string? value, Func<char, bool> predicate, [NotNullWhen(true)] out string? result)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result = null;
            return false;
        }

        string kept = new(value.Where(predicate).ToArray());
        result = kept.Length == 0 ? null : kept;
        return result is not null;
    }
}
