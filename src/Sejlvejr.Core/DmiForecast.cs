using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Sejlvejr.Core;

public sealed record ForecastStep(DateTimeOffset Time, IReadOnlyDictionary<string, double?> Values);

/// <summary>A model run for one grid point. <see cref="OffsetKm"/> is the distance from the asked position to that point.</summary>
public sealed record Series(string Collection, double Lat, double Lon, double OffsetKm, IReadOnlyList<ForecastStep> Steps);

public sealed record SeaCandidate(string Collection, double SearchKm);

public sealed record Usable(Series? Series, IReadOnlyList<string> Notes);

/// <summary>DMI's forecast API (HARMONIE weather, WAM waves, DKSS sea level). Open data, no key.</summary>
public sealed class ForecastClient
{
    public const string EdrBase = "https://opendataapi.dmi.dk/v1/forecastedr/collections";
    private const string SourceName = "DMI prognose";
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
    private static readonly int[] Rejected = { 400, 404, 422 };

    private readonly JsonFetcher fetch;
    /// <summary>Parameter names each collection has accepted, so a rejected name is only tried once per run.</summary>
    private readonly ConcurrentDictionary<string, string[]> accepted = new();

    public ForecastClient(JsonFetcher fetch)
    {
        this.fetch = fetch;
    }

    /// <summary>The whole latest model run for one grid point. No time filter is sent; the answer is small.</summary>
    public static string PositionUrl(string collection, double lat, double lon, IEnumerable<string> parameters)
    {
        var point = string.Create(CultureInfo.InvariantCulture, $"POINT({lon:F4} {lat:F4})");
        return $"{EdrBase}/{collection}/position?coords={Uri.EscapeDataString(point)}&crs=crs84&parameter-name={string.Join(",", parameters)}&f=GeoJSON";
    }

    /// <summary>Reads a GeoJSON position answer: one feature per time step, the values as properties next to "step".</summary>
    public static Series ParseSeries(string collection, double lat, double lon, JsonElement payload)
    {
        if (!payload.TryProp("features", out var features) || features.ValueKind != JsonValueKind.Array)
        {
            throw new SourceException(SourceName, $"uventet svar fra {collection}");
        }

        var gridLat = lat;
        var gridLon = lon;
        var steps = new List<ForecastStep>();
        foreach (var feature in features.EnumerateArray())
        {
            if (!feature.TryProp("properties", out var properties) || properties.ValueKind != JsonValueKind.Object) continue;
            if (properties.Time("step") is not DateTimeOffset time) continue;
            if (feature.TryProp("geometry", out var geometry) && geometry.TryProp("coordinates", out var coordinates) &&
                Geo.TryPosition(coordinates, out var pLon, out var pLat))
            {
                gridLon = pLon;
                gridLat = pLat;
            }
            var values = new Dictionary<string, double?>();
            foreach (var property in properties.EnumerateObject())
            {
                if (property.Name == "step") continue;
                values[property.Name] = property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDouble(out var number) && double.IsFinite(number)
                    ? number
                    : null;
            }
            steps.Add(new ForecastStep(time, values));
        }
        steps.Sort((a, b) => a.Time.CompareTo(b.Time));
        return new Series(collection, gridLat, gridLon, Geo.HaversineKm(lat, lon, gridLat, gridLon), steps);
    }

    private static Series Merge(IReadOnlyList<Series> parts)
    {
        var byTime = new SortedDictionary<DateTimeOffset, Dictionary<string, double?>>();
        foreach (var part in parts)
        {
            foreach (var step in part.Steps)
            {
                if (!byTime.TryGetValue(step.Time, out var values)) byTime[step.Time] = values = new Dictionary<string, double?>();
                foreach (var (name, value) in step.Values) values[name] = value;
            }
        }
        var steps = byTime.Select(pair => new ForecastStep(pair.Key, pair.Value)).ToList();
        return parts[0] with { Steps = steps };
    }

    private static bool IsRejection(SourceException error) => error.Status is int status && Rejected.Contains(status);

    /// <summary>
    /// Forecast for one position. If DMI rejects the request, the parameters are tried one by one, so a renamed
    /// or removed parameter costs that value and not the whole answer.
    /// </summary>
    public async Task<Series> PositionQueryAsync(string collection, double lat, double lon, IReadOnlyList<string> parameters, CancellationToken cancellationToken)
    {
        var wanted = accepted.TryGetValue(collection, out var known)
            ? known.Where(p => parameters.Contains(p)).ToArray()
            : parameters.ToArray();
        if (wanted.Length == 0) wanted = parameters.ToArray();

        async Task<Series> Ask(IReadOnlyList<string> names)
        {
            var payload = await fetch(PositionUrl(collection, lat, lon, names), SourceName, Ttl, cancellationToken).ConfigureAwait(false);
            return ParseSeries(collection, lat, lon, payload);
        }

        try
        {
            return await Ask(wanted).ConfigureAwait(false);
        }
        catch (SourceException error) when (IsRejection(error) && wanted.Length > 1)
        {
            var parts = new List<Series>();
            var good = new List<string>();
            foreach (var name in wanted)
            {
                try
                {
                    parts.Add(await Ask(new[] { name }).ConfigureAwait(false));
                    good.Add(name);
                }
                catch (SourceException inner) when (IsRejection(inner))
                {
                    // this one name is not known to DMI; carry on without it
                }
            }
            if (parts.Count == 0) throw;
            accepted[collection] = good.ToArray();
            return Merge(parts);
        }
    }

    /// <summary>
    /// Sea-model values for a position. Candidates are tried in order (finest grid first). A harbour often maps to a
    /// grid point on land, where the models only hold fill values; then the four points <see cref="SeaCandidate.SearchKm"/>
    /// away are asked and the closest one at sea is used.
    /// </summary>
    public async Task<Usable> FirstUsableAsync(
        IReadOnlyList<SeaCandidate> candidates,
        double lat,
        double lon,
        IReadOnlyList<string> parameters,
        string mustHave,
        double min,
        double max,
        double maxOffsetKm,
        CancellationToken cancellationToken)
    {
        var notes = new List<string>();
        bool AtSea(Series series) => series.Steps.Any(step => Units.InRange(step.Values.GetValueOrDefault(mustHave), min, max) is not null);
        Series FromAskedPosition(Series series) => series with { OffsetKm = Geo.HaversineKm(lat, lon, series.Lat, series.Lon) };

        foreach (var candidate in candidates)
        {
            try
            {
                var exact = FromAskedPosition(await PositionQueryAsync(candidate.Collection, lat, lon, parameters, cancellationToken).ConfigureAwait(false));
                if (AtSea(exact))
                {
                    if (exact.OffsetKm <= maxOffsetKm) return new Usable(exact, notes);
                    notes.Add($"{candidate.Collection}: nærmeste modelpunkt ligger {Format.Num(exact.OffsetKm)} km væk");
                    continue;
                }

                var around = new List<Series>();
                foreach (var (pLat, pLon) in Geo.RingAround(lat, lon, candidate.SearchKm))
                {
                    try
                    {
                        around.Add(FromAskedPosition(await PositionQueryAsync(candidate.Collection, pLat, pLon, parameters, cancellationToken).ConfigureAwait(false)));
                    }
                    catch (SourceException)
                    {
                        // one point failing is not a reason to give up on the others
                    }
                }
                var nearest = around.Where(s => AtSea(s) && s.OffsetKm <= maxOffsetKm).OrderBy(s => s.OffsetKm).FirstOrDefault();
                if (nearest is not null) return new Usable(nearest, notes);
                notes.Add($"{candidate.Collection}: ingen værdier inden for {Format.Num(candidate.SearchKm, 1)} km");
            }
            catch (SourceException error)
            {
                notes.Add($"{candidate.Collection}: {error.Message}");
            }
        }
        return new Usable(null, notes);
    }
}
