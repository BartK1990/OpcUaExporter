using System.Globalization;

namespace OpcUaExporter.UI;

/// <summary>
/// Display text for tag values, shared by the readings table, the trend legend
/// and the tag tree so a value looks the same everywhere and does not depend on
/// the machine's regional settings.
/// </summary>
public static class ValueFormatter
{
    /// <summary>
    /// Fixed, culture-independent 24-hour format for DateTime values — the same
    /// format the DateTime write field accepts. Values are shown as the server
    /// sent them (UTC), so a written value reads back unchanged.
    /// </summary>
    public const string DateTimeFormat = "yyyy-MM-dd HH:mm:ss";

    /// <summary>Formats a tag value for display; <see langword="null"/> becomes <paramref name="nullText"/>.</summary>
    public static string Format(object? value, string nullText = "")
    {
        return value switch
        {
            null => nullText,
            DateTime dt => dt.ToString(DateTimeFormat, CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.UtcDateTime.ToString(DateTimeFormat, CultureInfo.InvariantCulture),
            byte[] bytes => Convert.ToBase64String(bytes),
            Array array => "[" + string.Join(", ", EnumerateItems(array).Select(i => Format(i, "null"))) + "]",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? nullText
        };
    }

    /// <summary>
    /// The elements of an array value (a ByteString is one scalar, not an array of bytes),
    /// or <see langword="null"/> when <paramref name="value"/> is not an array.
    /// Multi-dimensional arrays are flattened in row-major order.
    /// </summary>
    public static IReadOnlyList<object?>? GetArrayItems(object? value) =>
        value is Array array and not byte[] ? EnumerateItems(array).ToList() : null;

    private static IEnumerable<object?> EnumerateItems(Array array) => array.Cast<object?>();
}
