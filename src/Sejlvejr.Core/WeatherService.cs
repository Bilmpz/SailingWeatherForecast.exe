namespace Sejlvejr.Core;

/// <summary>Gathers everything the tray shows into one snapshot. Each source may fail on its own without taking the rest down.</summary>
public sealed class WeatherService
{
    public const int ForecastHours = 36;
    public const double MaxSeaOffsetKm = 15;
    /// <summary>
    /// A measuring station counts as "at the harbour" only this close. Further off (an inland station
    /// such as Sjælsmark) the wind is different, so DMI's model for the harbour's own position is used instead.
    /// </summary>
    public const double MaxStationKm = 5;

    private const string WeatherCollection = "harmonie_dini_sf";
    private static readonly string[] WeatherParameters = { "wind-speed-10m", "wind-dir-10m", "gust-wind-speed-10m", "temperature-2m" };
    private static readonly string[] WaveParameters = { "significant-wave-height" };
    private static readonly string[] OceanParameters = { "sea-mean-deviation" };
    private static readonly SeaCandidate[] WaveModels = { new("wam_dw", 2.5), new("wam_nsb", 6) };
    private static readonly SeaCandidate[] OceanModels = { new("dkss_idw", 2.5), new("dkss_nsbs", 6) };

    private readonly ForecastClient forecast;
    private readonly ObservationClient observations;
    private readonly NiordClient niord;

    public WeatherService(JsonFetcher fetch)
    {
        forecast = new ForecastClient(fetch);
        observations = new ObservationClient(fetch);
        niord = new NiordClient(fetch);
    }

    private static async Task<(T? Value, string? Error)> Capture<T>(Func<Task<T>> work)
    {
        try
        {
            return (await work().ConfigureAwait(false), null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            return (default, error.Message);
        }
    }

    private static Dictionary<long, IReadOnlyDictionary<string, double?>> ByHour(Series? series)
    {
        var byHour = new Dictionary<long, IReadOnlyDictionary<string, double?>>();
        foreach (var step in series?.Steps ?? Array.Empty<ForecastStep>())
        {
            var utc = step.Time.UtcDateTime;
            if (utc.Minute != 0 || utc.Second != 0) continue;
            byHour[utc.Ticks / TimeSpan.TicksPerHour] = step.Values;
        }
        return byHour;
    }

    private static double? Value(IReadOnlyDictionary<string, double?>? values, string name) => values?.GetValueOrDefault(name);

    /// <summary>Hour-by-hour rows from the current hour onwards, merged from the three models.</summary>
    public static IReadOnlyList<HourRow> BuildRows(Series? weather, Series? waves, Series? ocean, DateTimeOffset now, int hours)
    {
        var w = ByHour(weather);
        var s = ByHour(waves);
        var o = ByHour(ocean);
        var start = now.UtcDateTime.Ticks / TimeSpan.TicksPerHour;
        var rows = new List<HourRow>();
        for (var key = start; key <= start + hours; key++)
        {
            w.TryGetValue(key, out var wv);
            s.TryGetValue(key, out var sv);
            o.TryGetValue(key, out var ov);
            if (wv is null && sv is null && ov is null) continue;
            var seaLevel = Units.InRange(Value(ov, "sea-mean-deviation"), -5, 6);
            rows.Add(new HourRow(
                new DateTimeOffset(key * TimeSpan.TicksPerHour, TimeSpan.Zero),
                Units.InRange(Value(wv, "wind-speed-10m"), 0, 90),
                Units.InRange(Value(wv, "wind-dir-10m"), 0, 360),
                Units.InRange(Value(wv, "gust-wind-speed-10m"), 0, 120),
                Units.KelvinToCelsius(Value(wv, "temperature-2m")),
                Units.InRange(Value(sv, "significant-wave-height"), 0, 30),
                seaLevel is double m ? m * 100 : null));
        }
        return rows;
    }

    public async Task<Snapshot> GetSnapshotAsync(Settings settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lat = settings.Latitude;
        var lon = settings.Longitude;
        var limits = settings.Limits;

        var weatherTask = Capture(() => forecast.PositionQueryAsync(WeatherCollection, lat, lon, WeatherParameters, cancellationToken));
        var wavesTask = forecast.FirstUsableAsync(WaveModels, lat, lon, WaveParameters, "significant-wave-height", 0, 30, MaxSeaOffsetKm, cancellationToken);
        var oceanTask = forecast.FirstUsableAsync(OceanModels, lat, lon, OceanParameters, "sea-mean-deviation", -5, 6, MaxSeaOffsetKm, cancellationToken);
        var measuredTask = Capture(() => observations.NearestWindAsync(lat, lon, MaxStationKm, now, cancellationToken));
        var waterTask = Capture(() => observations.NearestWaterLevelAsync(lat, lon, now, cancellationToken));
        var noticesTask = Capture(() => niord.NoticesNearAsync(lat, lon, settings.WarningRadiusKm, cancellationToken));
        await Task.WhenAll(weatherTask, wavesTask, oceanTask, measuredTask, waterTask, noticesTask).ConfigureAwait(false);

        var (weather, weatherError) = weatherTask.Result;
        var waves = wavesTask.Result;
        var ocean = oceanTask.Result;
        var (measured, measuredError) = measuredTask.Result;
        var (water, waterError) = waterTask.Result;
        var (notices, noticesError) = noticesTask.Result;

        var problems = new List<string>();
        if (weatherError is not null) problems.Add($"Vindprognose: {weatherError}");
        if (waves.Series is null) problems.Add($"Bølger: {string.Join("; ", waves.Notes)}");
        if (ocean.Series is null) problems.Add($"Vandstandsprognose: {string.Join("; ", ocean.Notes)}");
        if (measuredError is not null) problems.Add($"Målt vind: {measuredError}");
        if (waterError is not null) problems.Add($"Målt vandstand: {waterError}");
        if (noticesError is not null) problems.Add($"Advarsler: {noticesError}");

        var rows = BuildRows(weather, waves.Series, ocean.Series, now, ForecastHours);
        var first = rows.Count > 0 ? rows[0] : null;

        CurrentWind? current = null;
        if (measured is { } m)
        {
            current = new CurrentWind(
                m.Reading.WindMs,
                m.Reading.GustMs ?? first?.GustMs,
                m.Reading.WindDir ?? first?.WindDir,
                m.Reading.TempC ?? first?.TempC,
                ConditionSource.Measured,
                m.StationName,
                m.Reading.DistanceKm,
                m.Reading.ObservedAt);
        }
        else if (first?.WindMs is double forecastWind)
        {
            current = new CurrentWind(forecastWind, first.GustMs, first.WindDir, first.TempC, ConditionSource.Forecast, null, null, first.Time);
        }

        var waveNow = first?.WaveM;
        return new Snapshot
        {
            FetchedAt = now,
            Harbour = settings.Harbour,
            Limits = limits,
            Current = current,
            Forecast = rows,
            WaveM = waveNow,
            Water = water,
            SeaLevelForecastCm = first?.SeaLevelCm,
            Windows = Assessment.FindWindows(Assessment.Assess(rows, limits), settings.MinWindowHours),
            Notices = notices,
            Status = Assessment.Status(current?.WindMs, current?.GustMs, waveNow, limits),
            Problems = problems,
        };
    }
}
