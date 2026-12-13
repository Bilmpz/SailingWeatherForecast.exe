using System.Text.Json;
using Sejlvejr.Core;
using static Sejlvejr.Tests.Fixtures;

namespace Sejlvejr.Tests;

public class SourceTests
{
    private static JsonElement Json(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    [Fact]
    public void Builds_a_position_query_for_the_latest_run()
    {
        Assert.Equal(
            "https://opendataapi.dmi.dk/v1/forecastedr/collections/wam_dw/position?coords=POINT%2812.5889%2056.0079%29&crs=crs84&parameter-name=a,b&f=GeoJSON",
            ForecastClient.PositionUrl("wam_dw", Lat, Lon, new[] { "a", "b" }));
    }

    [Fact]
    public void Reads_time_steps_in_order_and_measures_the_distance_to_the_grid_point()
    {
        var payload = Json(Edr(12.5889, 56.0979, new[]
        {
            new Dictionary<string, object?> { ["step"] = Hour(2), ["a"] = 2.0, ["b"] = null },
            new Dictionary<string, object?> { ["step"] = Hour(1), ["a"] = 1.0, ["b"] = "NaN" },
            new Dictionary<string, object?> { ["step"] = "ikke en tid", ["a"] = 3.0 },
        }));
        var series = ForecastClient.ParseSeries("x", Lat, Lon, payload);
        Assert.Equal(new[] { RunStart.AddHours(1), RunStart.AddHours(2) }, series.Steps.Select(s => s.Time));
        Assert.Equal(1.0, series.Steps[0].Values["a"]);
        Assert.Null(series.Steps[0].Values["b"]);
        Assert.InRange(series.OffsetKm, 9.9, 10.1);
        Assert.Throws<SourceException>(() => ForecastClient.ParseSeries("x", Lat, Lon, Json("""{"message":"fejl"}""")));
    }

    [Fact]
    public async Task Asks_for_parameters_one_by_one_when_DMI_rejects_a_name()
    {
        var fake = new FakeFetcher()
            .Fail("parameter-name=a,b,c&", 400)
            .Fail("parameter-name=b&", 400)
            .On("parameter-name=a&", Edr(Lon, Lat, new[] { new Dictionary<string, object?> { ["step"] = Hour(0), ["a"] = 1.0 } }))
            .On("parameter-name=c&", Edr(Lon, Lat, new[] { new Dictionary<string, object?> { ["step"] = Hour(0), ["c"] = 3.0 } }))
            .On("parameter-name=a,c&", Edr(Lon, Lat, new[] { new Dictionary<string, object?> { ["step"] = Hour(0), ["a"] = 1.0, ["c"] = 3.0 } }));
        var client = new ForecastClient(fake.Fetch);

        var series = await client.PositionQueryAsync("x", Lat, Lon, new[] { "a", "b", "c" }, CancellationToken.None);
        Assert.Equal(1.0, series.Steps[0].Values["a"]);
        Assert.Equal(3.0, series.Steps[0].Values["c"]);
        Assert.Equal(4, fake.Calls.Count);

        await client.PositionQueryAsync("x", Lat, Lon, new[] { "a", "b", "c" }, CancellationToken.None);
        Assert.Contains("parameter-name=a,c&", fake.Calls[4]);

        var broken = new ForecastClient(new FakeFetcher().Fail("parameter-name", 503).Fetch);
        await Assert.ThrowsAsync<SourceException>(() => broken.PositionQueryAsync("y", Lat, Lon, new[] { "a", "b" }, CancellationToken.None));
    }

    [Fact]
    public async Task Looks_a_little_way_out_to_sea_when_the_harbour_is_land_in_the_model()
    {
        // The grid point at the harbour is land; the one 2.5 km east is water.
        var east = Edr(12.629, 56.0079, new[] { new Dictionary<string, object?> { ["step"] = Hour(0), ["significant-wave-height"] = 0.7 } });
        var fake = new FakeFetcher().On("/fine/", url => url.Contains("POINT%2812.62", StringComparison.Ordinal) ? east : OnLand());
        var client = new ForecastClient(fake.Fetch);

        var usable = await client.FirstUsableAsync(
            new[] { new SeaCandidate("fine", 2.5), new SeaCandidate("coarse", 6) },
            Lat, Lon, new[] { "significant-wave-height" }, "significant-wave-height", 0, 30, 15, CancellationToken.None);

        Assert.Equal("fine", usable.Series?.Collection);
        Assert.Equal(0.7, usable.Series!.Steps[0].Values["significant-wave-height"]);
        Assert.InRange(usable.Series.OffsetKm, 2.4, 2.6);
        Assert.Empty(usable.Notes);
        Assert.Equal(5, fake.Calls.Count);
    }

    [Fact]
    public async Task Falls_back_to_the_coarser_model_and_says_why()
    {
        var fake = new FakeFetcher().On("/fine/", OnLand()).On("/coarse/", Waves());
        var client = new ForecastClient(fake.Fetch);
        var usable = await client.FirstUsableAsync(
            new[] { new SeaCandidate("fine", 2.5), new SeaCandidate("coarse", 6) },
            Lat, Lon, new[] { "significant-wave-height" }, "significant-wave-height", 0, 30, 15, CancellationToken.None);
        Assert.Equal("coarse", usable.Series?.Collection);
        Assert.Single(usable.Notes);
        Assert.StartsWith("fine: ingen værdier inden for 2,5 km", usable.Notes[0]);
    }

    [Fact]
    public void Picks_the_nearest_station_with_fresh_wind()
    {
        var reading = ObservationClient.ParseNearestWind(Json(MetObservations()), Lat, Lon, 20, Now);
        Assert.NotNull(reading);
        Assert.Equal("06180", reading!.StationId);
        Assert.Equal(7.4, reading.WindMs);
        Assert.Equal(10.2, reading.GustMs);
        Assert.Equal(230.0, reading.WindDir);
        Assert.Equal(5.8, reading.TempC);
        Assert.InRange(reading.DistanceKm, 2, 4);

        var calm = MetObservations().Replace("\"value\":230", "\"value\":0");
        Assert.Null(ObservationClient.ParseNearestWind(Json(calm), Lat, Lon, 20, Now)!.WindDir);
        Assert.Null(ObservationClient.ParseNearestWind(Json(MetObservations()), Lat, Lon, 1, Now));
    }

    [Fact]
    public void Reads_tide_gauges_and_the_change_over_three_hours()
    {
        var stations = ObservationClient.ParseStations(Json(GaugeStations()));
        Assert.Equal(new[] { "30357", "30017", "88888" }, stations.Select(s => s.Id));
        Assert.Equal("sealev_dvr", ObservationClient.SeaLevelParameter(stations[0])?.Parameter);
        Assert.Equal("lokalt nul", ObservationClient.SeaLevelParameter(stations[1])?.Reference);
        Assert.Null(ObservationClient.SeaLevelParameter(stations[2]));

        var levels = ObservationClient.ParseObservations(Json(SeaLevels()));
        Assert.Equal(new[] { 21.0, -8.0, 5.0, 12.0 }, levels.Select(o => o.Value));
        Assert.Equal(7.0, ObservationClient.ChangeOver3Hours(levels));
        Assert.Null(ObservationClient.ChangeOver3Hours(levels.TakeLast(1).ToList()));
    }

    [Fact]
    public async Task Finds_the_water_level_at_the_nearest_gauge_that_has_measured()
    {
        var client = new ObservationClient(AllSources().Fetch);
        var water = await client.NearestWaterLevelAsync(Lat, Lon, Now, CancellationToken.None);
        Assert.NotNull(water);
        Assert.Equal("Helsingør", water!.StationName);
        Assert.Equal(12.0, water.ValueCm);
        Assert.Equal("DVR90", water.Reference);
        Assert.Equal(7.0, water.Change3hCm);
    }

    [Fact]
    public void Turns_a_Niord_message_into_a_notice()
    {
        var notice = NiordClient.ParseMessage(Json(Message), Lat, Lon);
        Assert.NotNull(notice);
        Assert.Equal("NW-061-26", notice!.Id);
        Assert.Equal("Sundet. Snekkersten. Fyr slukket", notice.Title);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 8, 30, 0, TimeSpan.Zero), notice.PublishedAt);
        Assert.InRange(notice.DistanceKm!.Value, 0.3, 0.6);

        var cable = NiordClient.ParseMessage(Json(Cable), Lat, Lon);
        Assert.InRange(cable!.DistanceKm!.Value, 6.8, 7.0);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1765350000000), cable.PublishedAt);
        Assert.Null(NiordClient.ParseMessage(Json(Unplaced), Lat, Lon)!.DistanceKm);
    }

    [Fact]
    public async Task Keeps_only_real_notices_inside_the_radius_from_the_official_address()
    {
        var fake = new FakeFetcher()
            .On("nautiskinformation.soefartsstyrelsen.dk", Messages(Far, Cable, Unplaced, Message, TestOnly));
        var client = new NiordClient(fake.Fetch);
        var notices = await client.NoticesNearAsync(Lat, Lon, 15, CancellationToken.None);
        Assert.Equal(new[] { "NW-061-26", "NM-775-26" }, notices.Select(n => n.Id));
        Assert.StartsWith("https://nautiskinformation.soefartsstyrelsen.dk/rest/public/v1/messages?", fake.Calls[0]);
        Assert.Contains("mainType=NW&mainType=NM", fake.Calls[0]);
        Assert.Single(fake.Calls);
    }

    [Fact]
    public void A_station_further_away_than_the_harbour_limit_is_not_used()
    {
        // 06181 is about 9 km from this point and 06180 about 21 km: neither is "at the harbour".
        Assert.Null(ObservationClient.ParseNearestWind(Json(MetObservations()), 56.09, 12.30, WeatherService.MaxStationKm, Now));
        Assert.Equal("06181", ObservationClient.ParseNearestWind(Json(MetObservations()), 56.09, 12.30, 20, Now)!.StationId);
    }

    [Fact]
    public void Reads_offsets_with_and_without_a_colon()
    {
        var expected = new DateTimeOffset(2026, 12, 10, 8, 30, 0, TimeSpan.Zero);
        Assert.Equal(expected, JsonExt.ParseTime("2026-12-10T08:30:00.000+0000"));
        Assert.Equal(expected, JsonExt.ParseTime("2026-12-10T09:30:00+01:00"));
        Assert.Equal(expected, JsonExt.ParseTime("2026-12-10T08:30:00Z"));
        Assert.Null(JsonExt.ParseTime("i går"));
    }
}
