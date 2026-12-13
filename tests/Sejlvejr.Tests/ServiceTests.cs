using Sejlvejr.Core;
using static Sejlvejr.Tests.Fixtures;

namespace Sejlvejr.Tests;

public class ServiceTests
{
    [Fact]
    public async Task Puts_a_normal_day_at_Snekkersten_together()
    {
        var service = new WeatherService(AllSources().Fetch);
        var snapshot = await service.GetSnapshotAsync(new Settings(), Now, CancellationToken.None);

        Assert.Empty(snapshot.Problems);
        var current = snapshot.Current!;
        Assert.Equal(ConditionSource.Measured, current.Source);
        Assert.Equal("Helsingør Fyr", current.StationName);
        Assert.Equal((7.4, 10.2, 230.0, 5.8), (current.WindMs, current.GustMs!.Value, current.WindDir!.Value, current.TempC!.Value));

        // Hourly rows from the current hour (10 UTC) and 36 hours on: the run ends at 09+39 = 48.
        Assert.Equal(RunStart.AddHours(1), snapshot.Forecast[0].Time);
        Assert.Equal(37, snapshot.Forecast.Count);
        Assert.Equal(6.0, snapshot.Forecast[0].WindMs);
        Assert.Equal(6.0, snapshot.Forecast[0].TempC!.Value, 3);
        Assert.Equal(12.0, snapshot.Forecast[0].SeaLevelCm!.Value, 3);
        Assert.Equal(0.5, snapshot.WaveM);

        Assert.Equal("Helsingør", snapshot.Water?.StationName);
        Assert.Equal(new[] { "NW-061-26", "NM-775-26" }, snapshot.Notices!.Select(n => n.Id));

        // Measured 7.4 m/s, gust 10.2 and 0.5 m waves: inside the default limits.
        Assert.Equal(WindStatus.Ok, snapshot.Status);

        // The forecast freshens to 13 m/s in hours 10-15 of the run, splitting the 36 hours in two windows.
        Assert.Equal(2, snapshot.Windows.Count);
        Assert.Equal((RunStart.AddHours(1), RunStart.AddHours(9)), (snapshot.Windows[0].From, snapshot.Windows[0].To));
        Assert.Equal((RunStart.AddHours(16), RunStart.AddHours(37)), (snapshot.Windows[1].From, snapshot.Windows[1].To));
    }

    [Fact]
    public async Task Uses_the_forecast_when_no_station_is_near_and_keeps_going_without_the_rest()
    {
        var fake = new FakeFetcher()
            .On("/harmonie_dini_sf/", Weather())
            .On("/metObs/collections/observation/", """{"type":"FeatureCollection","features":[]}""")
            .Fail("/wam_", 503)
            .Fail("/dkss_", 503)
            .Fail("/oceanObs/", 503)
            .Fail("/rest/public/v1/messages", 503);
        var snapshot = await new WeatherService(fake.Fetch).GetSnapshotAsync(new Settings { MaxWindMs = 5 }, Now, CancellationToken.None);

        Assert.Equal(ConditionSource.Forecast, snapshot.Current!.Source);
        Assert.Equal(6.0, snapshot.Current.WindMs);
        Assert.Equal(RunStart.AddHours(1), snapshot.Current.ValidAt);
        Assert.Equal(WindStatus.Over, snapshot.Status);
        Assert.Null(snapshot.WaveM);
        Assert.Null(snapshot.Water);
        Assert.Null(snapshot.Notices);
        Assert.Equal(4, snapshot.Problems.Count);
    }

    [Fact]
    public async Task Has_no_current_wind_when_every_source_is_down()
    {
        var fake = new FakeFetcher().Fail("https://", 503);
        var snapshot = await new WeatherService(fake.Fetch).GetSnapshotAsync(new Settings(), Now, CancellationToken.None);
        Assert.Null(snapshot.Current);
        Assert.Empty(snapshot.Forecast);
        Assert.Equal(WindStatus.Unknown, snapshot.Status);
        Assert.Equal(6, snapshot.Problems.Count);
    }
}
