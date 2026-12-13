using System.Text.Json;

namespace Sejlvejr.Core;

/// <summary>A DMI weather station's latest readings, as found in a metObs answer.</summary>
public sealed record MetReading(
    string StationId,
    double DistanceKm,
    double WindMs,
    double? GustMs,
    double? WindDir,
    double? TempC,
    DateTimeOffset ObservedAt);

public sealed record GaugeStation(string Id, string Name, string? Owner, double Lat, double Lon, IReadOnlyList<string> Parameters);

public sealed record Observation(DateTimeOffset Time, double Value);

/// <summary>Measurements from DMI's open data: weather stations (metObs) and tide gauges (oceanObs). No key.</summary>
public sealed class ObservationClient
{
    public const string MetBase = "https://opendataapi.dmi.dk/v2/metObs/collections";
    public const string OceanBase = "https://opendataapi.dmi.dk/v2/oceanObs/collections";
    private const string MetSource = "DMI målinger";
    private const string OceanSource = "DMI vandstand";

    /// <summary>Sea-level series in order of preference, with the reference level each is measured against.</summary>
    public static readonly IReadOnlyList<(string Parameter, string Reference)> SeaLevelParameters = new[]
    {
        ("sealev_dvr", "DVR90"),
        ("sealev_ln", "lokalt nul"),
    };

    private readonly JsonFetcher fetch;

    public ObservationClient(JsonFetcher fetch)
    {
        this.fetch = fetch;
    }

    private static IEnumerable<JsonElement> Features(JsonElement payload, string source, string what)
    {
        if (!payload.TryProp("features", out var features) || features.ValueKind != JsonValueKind.Array)
        {
            throw new SourceException(source, $"uventet svar ({what})");
        }
        return features.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.Object);
    }

    /// <summary>
    /// Picks the nearest station that has measured wind within the last 70 minutes. "wind_dir" 0 means calm,
    /// so it is read as no direction.
    /// </summary>
    public static MetReading? ParseNearestWind(JsonElement payload, double lat, double lon, double maxKm, DateTimeOffset now)
    {
        var stations = new Dictionary<string, (double Lat, double Lon, Dictionary<string, Observation> Latest)>();
        foreach (var feature in Features(payload, MetSource, "målinger"))
        {
            if (!feature.TryProp("properties", out var properties)) continue;
            var stationId = properties.Str("stationId");
            var parameter = properties.Str("parameterId");
            var observed = properties.Time("observed");
            var value = properties.Num("value");
            if (stationId is null || parameter is null || observed is not DateTimeOffset time || value is not double number) continue;
            if (!feature.TryProp("geometry", out var geometry) || !geometry.TryProp("coordinates", out var coordinates) ||
                !Geo.TryPosition(coordinates, out var sLon, out var sLat))
            {
                continue;
            }
            if (!stations.TryGetValue(stationId, out var station))
            {
                station = (sLat, sLon, new Dictionary<string, Observation>());
                stations[stationId] = station;
            }
            if (!station.Latest.TryGetValue(parameter, out var previous) || previous.Time < time)
            {
                station.Latest[parameter] = new Observation(time, number);
            }
        }

        MetReading? best = null;
        foreach (var (id, station) in stations)
        {
            if (!station.Latest.TryGetValue("wind_speed", out var wind) || now - wind.Time > TimeSpan.FromMinutes(70)) continue;
            if (Units.InRange(wind.Value, 0, 90) is null) continue;
            var distance = Geo.HaversineKm(lat, lon, station.Lat, station.Lon);
            if (distance > maxKm || (best is not null && distance >= best.DistanceKm)) continue;

            double? Latest(string name, double min, double max) =>
                station.Latest.TryGetValue(name, out var observation) && now - observation.Time <= TimeSpan.FromMinutes(70)
                    ? Units.InRange(observation.Value, min, max)
                    : null;

            var direction = Latest("wind_dir", 0, 360);
            best = new MetReading(
                id,
                distance,
                wind.Value,
                Latest("wind_max", 0, 120),
                direction is double d && d > 0 ? d % 360 : null,
                Latest("temp_dry", -60, 60),
                wind.Time);
        }
        return best;
    }

    public async Task<(MetReading Reading, string StationName)?> NearestWindAsync(double lat, double lon, double maxKm, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var url = $"{MetBase}/observation/items?bbox={Geo.Bbox(lat, lon, maxKm)}&period=latest-hour&limit=3000";
        var payload = await fetch(url, MetSource, TimeSpan.FromMinutes(5), cancellationToken).ConfigureAwait(false);
        var reading = ParseNearestWind(payload, lat, lon, maxKm, now);
        if (reading is null) return null;
        return (reading, await MetStationNameAsync(reading.StationId, cancellationToken).ConfigureAwait(false));
    }

    private async Task<string> MetStationNameAsync(string stationId, CancellationToken cancellationToken)
    {
        try
        {
            var payload = await fetch($"{MetBase}/station/items?stationId={Uri.EscapeDataString(stationId)}", MetSource, TimeSpan.FromHours(24), cancellationToken)
                .ConfigureAwait(false);
            var name = Features(payload, MetSource, "station")
                .Select(f => f.TryProp("properties", out var p) ? p.Str("name") : null)
                .LastOrDefault(n => n is not null);
            if (name is not null) return name;
        }
        catch (SourceException)
        {
            // the name is a nicety; the measurement stands without it
        }
        return $"DMI-station {stationId}";
    }

    /// <summary>Reads the tide-gauge list. A station appears once per period it has existed in; the last active entry wins.</summary>
    public static IReadOnlyList<GaugeStation> ParseStations(JsonElement payload)
    {
        var byId = new Dictionary<string, GaugeStation>();
        foreach (var feature in Features(payload, OceanSource, "stationer"))
        {
            if (!feature.TryProp("properties", out var properties)) continue;
            var id = properties.Str("stationId");
            if (id is null) continue;
            if (properties.Str("status") is string status && !status.Equals("Active", StringComparison.OrdinalIgnoreCase)) continue;
            if (!feature.TryProp("geometry", out var geometry) || !geometry.TryProp("coordinates", out var coordinates) ||
                !Geo.TryPosition(coordinates, out var sLon, out var sLat))
            {
                continue;
            }
            var parameters = properties.Arr("parameterId")
                .Where(p => p.ValueKind == JsonValueKind.String)
                .Select(p => p.GetString()!)
                .ToList();
            byId[id] = new GaugeStation(id, properties.Str("name") ?? id, properties.Str("owner"), sLat, sLon, parameters);
        }
        return byId.Values.ToList();
    }

    /// <summary>Which sea-level series to ask a station for. Stations that do not list their parameters get the standard one.</summary>
    public static (string Parameter, string Reference)? SeaLevelParameter(GaugeStation station)
    {
        if (station.Parameters.Count == 0) return SeaLevelParameters[0];
        foreach (var candidate in SeaLevelParameters)
        {
            if (station.Parameters.Contains(candidate.Parameter)) return candidate;
        }
        return null;
    }

    public static IReadOnlyList<Observation> ParseObservations(JsonElement payload)
    {
        var observations = new List<Observation>();
        foreach (var feature in Features(payload, OceanSource, "observationer"))
        {
            if (!feature.TryProp("properties", out var properties)) continue;
            if (properties.Time("observed") is DateTimeOffset time && properties.Num("value") is double value)
            {
                observations.Add(new Observation(time, value));
            }
        }
        observations.Sort((a, b) => a.Time.CompareTo(b.Time));
        return observations;
    }

    /// <summary>Change over roughly the last three hours; null if there is no reading that far back.</summary>
    public static double? ChangeOver3Hours(IReadOnlyList<Observation> observations)
    {
        if (observations.Count == 0) return null;
        var latest = observations[^1];
        var target = latest.Time - TimeSpan.FromHours(3);
        var earlier = observations
            .Where(o => (o.Time - target).Duration() <= TimeSpan.FromMinutes(30))
            .OrderBy(o => (o.Time - target).Duration())
            .FirstOrDefault();
        return earlier is null ? null : latest.Value - earlier.Value;
    }

    /// <summary>The latest sea level at the nearest tide gauge that has measured within the last three hours.</summary>
    public async Task<WaterLevel?> NearestWaterLevelAsync(double lat, double lon, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var stationsPayload = await fetch($"{OceanBase}/station/items?status=Active&limit=1000", OceanSource, TimeSpan.FromHours(24), cancellationToken)
            .ConfigureAwait(false);
        var nearest = ParseStations(stationsPayload)
            .Select(station => (Station: station, Series: SeaLevelParameter(station), DistanceKm: Geo.HaversineKm(lat, lon, station.Lat, station.Lon)))
            .Where(s => s.Series is not null && s.DistanceKm <= 40)
            .OrderBy(s => s.DistanceKm)
            .Take(3);

        foreach (var (station, series, distance) in nearest)
        {
            var (parameter, reference) = series!.Value;
            var url = $"{OceanBase}/observation/items?stationId={Uri.EscapeDataString(station.Id)}&parameterId={parameter}&period=latest-day&limit=1000";
            IReadOnlyList<Observation> observations;
            try
            {
                observations = ParseObservations(await fetch(url, OceanSource, TimeSpan.FromMinutes(5), cancellationToken).ConfigureAwait(false));
            }
            catch (SourceException)
            {
                continue;
            }
            if (observations.Count == 0 || now - observations[^1].Time > TimeSpan.FromHours(3)) continue;
            var latest = observations[^1];
            return new WaterLevel(station.Name, distance, latest.Value, reference, latest.Time, ChangeOver3Hours(observations));
        }
        return null;
    }
}
