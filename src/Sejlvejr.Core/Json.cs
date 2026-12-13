using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sejlvejr.Core;

/// <summary>Forgiving readers for JSON answers whose exact shape is not guaranteed.</summary>
public static class JsonExt
{
    private static readonly Regex OffsetWithoutColon = new(@"([+-]\d{2})(\d{2})$", RegexOptions.Compiled);

    public static bool TryProp(this JsonElement element, string name, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value);
    }

    public static string? Str(this JsonElement element, string name)
    {
        if (!element.TryProp(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()) ? null : value.GetString()!.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    public static double? Num(this JsonElement element, string name)
    {
        if (!element.TryProp(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)) return number;
        if (value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            double.IsFinite(parsed))
        {
            return parsed;
        }
        return null;
    }

    public static IEnumerable<JsonElement> Arr(this JsonElement element, string name) =>
        element.TryProp(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? (IEnumerable<JsonElement>)value.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    /// <summary>Reads an ISO 8601 text (with or without a colon in the offset) or a Unix time in milliseconds.</summary>
    public static DateTimeOffset? Time(this JsonElement element, string name)
    {
        if (!element.TryProp(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var millis) && millis > 0)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(millis);
        }
        return value.ValueKind == JsonValueKind.String ? ParseTime(value.GetString()) : null;
    }

    public static DateTimeOffset? ParseTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var normalised = OffsetWithoutColon.Replace(text.Trim(), "$1:$2");
        return DateTimeOffset.TryParse(normalised, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time.ToUniversalTime()
            : null;
    }
}
