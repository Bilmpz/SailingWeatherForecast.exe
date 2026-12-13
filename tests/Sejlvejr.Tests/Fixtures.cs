using System.Globalization;
using System.Text.Json;
using Sejlvejr.Core;

namespace Sejlvejr.Tests;

/// <summary>Answers requests from canned JSON: the first route whose fragment occurs in the URL wins.</summary>
internal sealed class FakeFetcher
{
    private readonly List<(string Fragment, Func<string, string> Answer)> routes = new();

    public List<string> Calls { get; } = new();

    public FakeFetcher On(string fragment, string json) => On(fragment, _ => json);

    public FakeFetcher On(string fragment, Func<string, string> answer)
    {
        routes.Add((fragment, answer));
        return this;
    }

    public FakeFetcher Fail(string fragment, int status) =>
        On(fragment, _ => throw new SourceException("test", $"svarede HTTP {status}", status));

    public Task<JsonElement> Fetch(string url, string sourceName, TimeSpan ttl, CancellationToken cancellationToken)
    {
        lock (Calls) Calls.Add(url);
        foreach (var (fragment, answer) in routes)
        {
            if (!url.Contains(fragment, StringComparison.Ordinal)) continue;
            using var document = JsonDocument.Parse(answer(url));
            return Task.FromResult(document.RootElement.Clone());
        }
        throw new SourceException(sourceName, "svarede HTTP 404", 404);
    }
}

internal static class Fixtures
{
    public static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 20, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset RunStart = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
    public const double Lat = 56.0079;
    public const double Lon = 12.5889;

    public static string Iso(DateTimeOffset time) => time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public static string Hour(int offset) => Iso(RunStart.AddHours(offset));

    /// <summary>A GeoJSON answer shaped like DMI's forecast API: one feature per time step.</summary>
    public static string Edr(double lon, double lat, IEnumerable<Dictionary<string, object?>> steps) =>
        JsonSerializer.Serialize(new
        {
            type = "FeatureCollection",
            features = steps.Select(properties => new
            {
                type = "Feature",
                geometry = new { type = "Point", coordinates = new[] { lon, lat } },
                properties,
            }),
        });

    private static bool Rough(int hour) => hour >= 10 && hour < 16;

    /// <summary>40 hours from 09 UTC: a steady south-westerly that freshens to 13 m/s from hour 10 to 15.</summary>
    public static string Weather() => Edr(12.60, 56.01, Enumerable.Range(0, 40).Select(i => new Dictionary<string, object?>
    {
        ["step"] = Hour(i),
        ["wind-speed-10m"] = Rough(i) ? 13.0 : 6.0,
        ["wind-dir-10m"] = 225.0,
        ["gust-wind-speed-10m"] = Rough(i) ? 18.0 : 9.0,
        ["temperature-2m"] = 279.15,
    }));

    public static string Waves() => Edr(12.62, 56.01, Enumerable.Range(0, 40).Select(i => new Dictionary<string, object?>
    {
        ["step"] = Hour(i),
        ["significant-wave-height"] = Rough(i) ? 1.4 : 0.5,
    }));

    public static string Ocean() => Edr(12.61, 56.00, Enumerable.Range(0, 40).Select(i => new Dictionary<string, object?>
    {
        ["step"] = Hour(i),
        ["sea-mean-deviation"] = 0.12,
    }));

    /// <summary>What the models return for a grid point on land: fill values instead of numbers.</summary>
    public static string OnLand() => Edr(12.5889, 56.0079, Enumerable.Range(0, 3).Select(i => new Dictionary<string, object?>
    {
        ["step"] = Hour(i),
        ["significant-wave-height"] = 9999.0,
        ["sea-mean-deviation"] = null,
    }));

    private static object MetFeature(string stationId, double lon, double lat, string parameter, DateTimeOffset observed, double value) => new
    {
        type = "Feature",
        geometry = new { type = "Point", coordinates = new[] { lon, lat } },
        properties = new { stationId, parameterId = parameter, observed = Iso(observed), value },
    };

    /// <summary>Two weather stations: one 4 km away with fresh readings, one further off, and one close by with only old wind.</summary>
    public static string MetObservations() => JsonSerializer.Serialize(new
    {
        type = "FeatureCollection",
        features = new[]
        {
            MetFeature("06180", 12.62, 56.03, "wind_speed", Now.AddMinutes(-20), 7.4),
            MetFeature("06180", 12.62, 56.03, "wind_speed", Now.AddMinutes(-30), 7.0),
            MetFeature("06180", 12.62, 56.03, "wind_max", Now.AddMinutes(-20), 10.2),
            MetFeature("06180", 12.62, 56.03, "wind_dir", Now.AddMinutes(-20), 230),
            MetFeature("06180", 12.62, 56.03, "temp_dry", Now.AddMinutes(-20), 5.8),
            MetFeature("06181", 12.45, 56.09, "wind_speed", Now.AddMinutes(-20), 4.0),
            MetFeature("06182", 12.59, 56.008, "wind_speed", Now.AddMinutes(-200), 2.0),
        },
    });

    public static string MetStation() => """
        {"type":"FeatureCollection","features":[
          {"type":"Feature","geometry":{"type":"Point","coordinates":[12.62,56.03]},"properties":{"stationId":"06180","name":"Gammelt navn"}},
          {"type":"Feature","geometry":{"type":"Point","coordinates":[12.62,56.03]},"properties":{"stationId":"06180","name":"Helsingør Fyr"}}
        ]}
        """;

    public static string GaugeStations() => """
        {"type":"FeatureCollection","features":[
          {"type":"Feature","geometry":{"type":"Point","coordinates":[12.6136,56.0395]},"properties":{"stationId":"30357","name":"Helsingør","owner":"DMI","status":"Active","parameterId":["sealev_dvr","sealev_ln","tw"]}},
          {"type":"Feature","geometry":{"type":"Point","coordinates":[12.4571,56.0934]},"properties":{"stationId":"30017","name":"Hornbæk","owner":"DMI","status":"Active","parameterId":["sealev_ln"]}},
          {"type":"Feature","geometry":{"type":"Point","coordinates":[12.60,56.00]},"properties":{"stationId":"99999","name":"Nedlagt","status":"Inactive","parameterId":["sealev_dvr"]}},
          {"type":"Feature","geometry":{"type":"Point","coordinates":[12.59,56.01]},"properties":{"stationId":"88888","name":"Kun temperatur","status":"Active","parameterId":["tw"]}},
          {"type":"Feature","geometry":null,"properties":{"stationId":"77777"}}
        ]}
        """;

    public static string SeaLevels() => JsonSerializer.Serialize(new
    {
        type = "FeatureCollection",
        features = new[] { (-200, -8.0), (-188, 5.0), (-10, 12.0), (-330, 21.0) }.Select(p => new
        {
            type = "Feature",
            properties = new { observed = Iso(Now.AddMinutes(p.Item1)), value = p.Item2, stationId = "30357", parameterId = "sealev_dvr" },
        }),
    });

    public const string Message = """
        {
          "id": "0f1e2d3c", "shortId": "NW-061-26", "mainType": "NW", "type": "LOCAL_WARNING",
          "publishDateFrom": "2026-12-10T08:30:00.000+0000",
          "descs": [{"lang":"en","title":"Light unlit"},{"lang":"da","title":"Sundet. Snekkersten. Fyr slukket"}],
          "parts": [{"descs":[{"lang":"da","subject":"Fyr slukket","details":"<p>Fyret er slukket.</p>"}],
                     "geometry":{"type":"FeatureCollection","features":[{"type":"Feature","geometry":{"type":"Point","coordinates":[12.595,56.010]}}]}}]
        }
        """;

    public const string Cable = """
        {
          "shortId": "NM-775-26", "mainType": "NM", "type": "TEMPORARY_NOTICE", "publishDateFrom": 1765350000000,
          "descs": [{"lang":"da","title":"Kabelarbejde"}],
          "parts": [{"descs":[{"lang":"da","details":"Arbejde langs kabeltracé."}],
                     "geometry":{"type":"LineString","coordinates":[[12.40,56.07],[12.80,56.07]]}}]
        }
        """;

    /// <summary>A test message right at the harbour, as a test server sends them. Must never be shown.</summary>
    public const string TestOnly = """
        {"shortId":"NM-1111-26","mainType":"NM",
         "descs":[{"lang":"da","title":"[TEST DATA - NOT FOR NAVIGATION] Danmark. Sundet. Kabelarbejde."}],
         "parts":[{"geometry":{"type":"Point","coordinates":[12.59,56.01]}}]}
        """;

    public const string Far = """
        {"shortId":"NM-001-26","mainType":"NM","descs":[{"lang":"da","title":"Langt væk"}],
         "parts":[{"geometry":{"type":"Point","coordinates":[8.4,55.5]}}]}
        """;

    public const string Unplaced = """
        {"id":"abc","mainType":"NM","descs":[{"lang":"da","title":"Rettelser til søkort"}],"parts":[]}
        """;

    public static string Messages(params string[] messages) => "[" + string.Join(",", messages) + "]";

    /// <summary>A fetcher with every source answering, as for a normal day at Snekkersten.</summary>
    public static FakeFetcher AllSources() => new FakeFetcher()
        .On("/harmonie_dini_sf/", Weather())
        .On("/wam_dw/", Waves())
        .On("/dkss_idw/", Ocean())
        .On("/metObs/collections/observation/", MetObservations())
        .On("/metObs/collections/station/", MetStation())
        .On("/oceanObs/collections/station/", GaugeStations())
        .On("stationId=30357&parameterId=sealev_dvr", SeaLevels())
        .On("/rest/public/v1/messages", Messages(Far, Cable, Unplaced, Message));
}
