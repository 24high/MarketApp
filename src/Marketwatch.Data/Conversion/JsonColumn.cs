using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Marketwatch.Data.Conversion;

/// <summary>
/// Stores structured values (match rules, centroids, attribute bags) as JSON text columns.
/// The matching <see cref="ValueComparer{T}"/> is mandatory: without it EF Core compares such values by
/// reference and silently misses changes to a collection that was mutated in place.
/// </summary>
internal static class JsonColumn
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.General)
    {
        WriteIndented = false,

        // Enums are written as text so a stored JSON column stays readable in a SQL browser and a
        // reordered enum cannot silently change the meaning of existing rows.
        Converters = { new JsonStringEnumConverter() },
    };

    public static ValueConverter<T, string> Converter<T>()
        where T : notnull =>
        new(
            value => Serialize(value),
            json => Deserialize<T>(json));

    public static ValueComparer<T> Comparer<T>()
        where T : notnull =>
        new(
            (left, right) => Serialize(left!) == Serialize(right!),
            value => Serialize(value).GetHashCode(StringComparison.Ordinal),
            value => Deserialize<T>(Serialize(value)));

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, SerializerOptions);

    private static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, SerializerOptions)
        ?? throw new InvalidOperationException($"Stored JSON could not be read back as {typeof(T).Name}: {json}");
}
