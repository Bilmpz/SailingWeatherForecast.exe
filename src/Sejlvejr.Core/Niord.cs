using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sejlvejr.Core;

/// <summary>
/// Niord is the Danish system for navigational warnings (NW) and Notices to Mariners (NM),
/// read from the Danish Maritime Authority's public address. Test messages are never shown.
/// </summary>
public sealed class NiordClient
{
    public static readonly IReadOnlyList<string> Bases = new[] { "https://nautiskinformation.soefartsstyrelsen.dk" };
    private const string SourceName = "Niord";
    private const string MessagesPath = "/rest/public/v1/messages";
    private static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);

    private readonly JsonFetcher fetch;
    private string? workingBase;

    public NiordClient(JsonFetcher fetch)
    {
        this.fetch = fetch;
    }

    public static string MessagesUrl(string baseUrl, double lat, double lon, double radiusKm) =>
        $"{baseUrl}{MessagesPath}?lang=da&dateFormat=ISO_8601&wkt={Uri.EscapeDataString(Geo.BoxWkt(lat, lon, radiusKm))}&mainType=NW&mainType=NM";

    /// <summary>Picks the Danish text when a message carries several languages.</summary>
    private static JsonElement? PickDesc(JsonElement owner)
    {
        JsonElement? first = null;
        foreach (var desc in owner.Arr("descs"))
        {
            if (desc.ValueKind != JsonValueKind.Object) continue;
            if (desc.Str("lang") == "da") return desc;
            first ??= desc;
        }
        return first;
    }

    public static Notice? ParseMessage(JsonElement raw, double lat, double lon)
    {
        if (raw.ValueKind != JsonValueKind.Object) return null;
        var id = raw.Str("shortId") ?? raw.Str("id");
        if (id is null) return null;

        double? distance = null;
        string? firstText = null;
        foreach (var part in raw.Arr("parts"))
        {
            if (part.TryProp("geometry", out var geometry) && Geo.DistanceToGeoJson(geometry, lat, lon) is double d)
            {
                distance = distance is double best ? Math.Min(best, d) : d;
            }
            if (firstText is null && PickDesc(part) is JsonElement desc)
            {
                firstText = desc.Str("subject") ?? (desc.Str("details") is string details ? Tags.Replace(details, " ").Trim() : null);
            }
        }
        var title = (PickDesc(raw) is JsonElement messageDesc ? messageDesc.Str("title") : null)
            ?? (firstText is null ? null : firstText.Length > 80 ? firstText[..80] : firstText)
            ?? id;

        return new Notice(
            id,
            raw.Str("mainType") ?? "",
            raw.Str("type"),
            title,
            distance,
            raw.Time("publishDateFrom") ?? raw.Time("created"));
    }

    /// <summary>True for messages marked as test data ("[TEST DATA - NOT FOR NAVIGATION]").</summary>
    public static bool IsTestData(Notice notice) =>
        notice.Title.Contains("TEST DATA", StringComparison.OrdinalIgnoreCase)
        || notice.Title.Contains("NOT FOR NAVIGATION", StringComparison.OrdinalIgnoreCase);

    /// <summary>Active warnings and notices with a position inside the radius, nearest first.</summary>
    public async Task<IReadOnlyList<Notice>> NoticesNearAsync(double lat, double lon, double radiusKm, CancellationToken cancellationToken)
    {
        var bases = workingBase is null ? Bases : new[] { workingBase }.Concat(Bases.Where(b => b != workingBase)).ToList();
        JsonElement? payload = null;
        Exception? lastError = null;
        foreach (var baseUrl in bases)
        {
            try
            {
                payload = await fetch(MessagesUrl(baseUrl, lat, lon, radiusKm), SourceName, TimeSpan.FromMinutes(10), cancellationToken).ConfigureAwait(false);
                workingBase = baseUrl;
                break;
            }
            catch (SourceException error)
            {
                lastError = error;
            }
        }
        if (payload is not JsonElement answer) throw lastError ?? new SourceException(SourceName, "kunne ikke nås");

        IEnumerable<JsonElement> messages = answer.ValueKind == JsonValueKind.Array
            ? answer.EnumerateArray()
            : answer.ValueKind == JsonValueKind.Object && answer.TryProp("messages", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray()
                : throw new SourceException(SourceName, "uventet svar");

        return messages
            .Select(raw => ParseMessage(raw, lat, lon))
            .Where(n => n is not null && n.DistanceKm is double d && d <= radiusKm)
            .Select(n => n!)
            .Where(n => !IsTestData(n))
            .OrderBy(n => n.DistanceKm)
            .ToList();
    }
}
