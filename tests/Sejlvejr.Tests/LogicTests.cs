using Sejlvejr.Core;
using static Sejlvejr.Tests.Fixtures;

namespace Sejlvejr.Tests;

public class LogicTests
{
    private static readonly Limits Default = new Settings().Limits;

    private static HourRow Row(int hour, double? wind, double? gust = null, double? wave = null) =>
        new(RunStart.AddHours(hour), wind, 225, gust, 6, wave, 10);

    [Fact]
    public void Names_wind_the_Danish_way()
    {
        Assert.Equal(new[] { "N", "NØ", "SV", "N", "N", "V" }, new[] { 0.0, 45, 225, 349, 359, -90 }.Select(Units.Compass));
        Assert.Equal(new[] { 0, 1, 3, 4, 5, 6, 10, 12 }, new[] { 0, 0.3, 5.4, 5.5, 10.7, 10.8, 24.5, 40 }.Select(Units.Beaufort));
        Assert.Equal("frisk vind", Units.BeaufortName(9));
        Assert.Equal(19.4, Math.Round(Units.ToKnots(10), 1));
        Assert.Equal(6.0, Units.KelvinToCelsius(279.15)!.Value, 3);
        Assert.Equal(6.0, Units.KelvinToCelsius(6));
        Assert.Null(Units.InRange(9999, 0, 30));
    }

    [Fact]
    public void Writes_numbers_and_times_the_Danish_way()
    {
        Assert.Equal("0,6", Format.Num(0.64, 1));
        Assert.Equal("0,0", Format.Num(-0.04, 1));
        Assert.Equal("13", Format.Num(12.5));
        Assert.Equal("+12", Format.Signed(12.2));
        Assert.Equal("−8", Format.Signed(-7.6));
        Assert.Equal("0", Format.Signed(0.3));
        Assert.Equal("i dag 11:00–15:00", Format.Span(RunStart.AddHours(2), RunStart.AddHours(6), Now, TimeZoneInfo.Utc));
        Assert.Equal("i morgen 09:00–12:00", Format.Span(RunStart.AddHours(24), RunStart.AddHours(27), Now, TimeZoneInfo.Utc));
        Assert.Equal("i dag 21:00 – i morgen 03:00", Format.Span(RunStart.AddHours(12), RunStart.AddHours(18), Now, TimeZoneInfo.Utc));
        Assert.Equal("tir 15/12", Format.Day(RunStart.AddDays(2), Now, TimeZoneInfo.Utc));
        Assert.Equal("Snekkersten H…", Format.Truncate("Snekkersten Havn", 14));
        Assert.Equal("Snekkersten…", Format.Truncate("Snekkersten Havn", 13));
        Assert.Equal("Snekkersten Havn", Format.Truncate("Snekkersten Havn", 16));
    }

    [Fact]
    public void Measures_distances_on_the_sea()
    {
        Assert.InRange(Geo.HaversineKm(56.03, 12.63, 56.03, 12.69), 3.68, 3.78);
        var ring = Geo.RingAround(56, 12, 111.195);
        Assert.Equal(57, ring[0].Lat, 3);
        Assert.Equal(55, ring[2].Lat, 3);
        Assert.Equal("10.2117,55.0000,13.7883,57.0000", Geo.Bbox(56, 12, 111.195));
        Assert.StartsWith("POLYGON((10.2117 55.0000, 13.7883 55.0000", Geo.BoxWkt(56, 12, 111.195));
    }

    [Fact]
    public void Finds_sailing_windows_and_says_what_breaks_the_limits()
    {
        var rows = new[] { Row(0, 6, 9, 0.5), Row(1, 7, 10, 0.6), Row(2, 12, 16, 1.2), Row(3, 6, 9), Row(4, 5, 8), Row(5, 5, 8), Row(6, null) };
        var assessed = Assessment.Assess(rows, Default);
        Assert.Equal(new[] { "", "", "vind,vindstød,bølger", "", "", "", "vind ukendt" }, assessed.Select(a => string.Join(",", a.Reasons)));

        var windows = Assessment.FindWindows(assessed, 1);
        Assert.Equal(2, windows.Count);
        Assert.Equal((RunStart, RunStart.AddHours(1), 1), (windows[0].From, windows[0].To, windows[0].Hours));
        Assert.Equal((RunStart.AddHours(3), RunStart.AddHours(5), 2), (windows[1].From, windows[1].To, windows[1].Hours));
        Assert.Equal(6.0, windows[1].MaxWindMs);
        Assert.Equal(9.0, windows[1].MaxGustMs);
        Assert.Single(Assessment.FindWindows(assessed, 2));
    }

    [Fact]
    public void Turns_amber_near_the_limits_and_red_over_them()
    {
        Assert.Equal(WindStatus.Unknown, Assessment.Status(null, 5, 0.2, Default));
        Assert.Equal(WindStatus.Ok, Assessment.Status(6, 9, 0.5, Default));
        Assert.Equal(WindStatus.Near, Assessment.Status(8, 9, 0.5, Default));
        Assert.Equal(WindStatus.Near, Assessment.Status(6, 12, 0.5, Default));
        Assert.Equal(WindStatus.Over, Assessment.Status(6, 15, 0.5, Default));
        Assert.Equal(WindStatus.Over, Assessment.Status(11, 12, null, Default));
        Assert.Equal(new[] { "vind 11 m/s", "bølger 1,3 m" }, Assessment.OverLimits(11, 12, 1.3, Default));
    }

    [Fact]
    public void Keeps_settings_inside_sensible_ranges_and_survives_a_round_trip()
    {
        var weird = new Settings { HarbourName = "  ", Latitude = 80, MaxWindMs = double.NaN, MinWindowHours = 0, RefreshMinutes = 1 }.Normalized();
        Assert.Equal("Snekkersten Havn", weird.HarbourName);
        Assert.Equal(59, weird.Latitude);
        Assert.Equal(10, weird.MaxWindMs);
        Assert.Equal(1, weird.MinWindowHours);
        Assert.Equal(5, weird.RefreshMinutes);

        var folder = Path.Combine(Path.GetTempPath(), "sejlvejr-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new Storage(folder);
            Assert.False(storage.SettingsExist);
            Assert.Equal("Snekkersten Havn", storage.LoadSettings().HarbourName);
            storage.SaveSettings(new Settings { HarbourName = "Hornbæk Havn", MaxWindMs = 8 });
            Assert.True(storage.SettingsExist);
            Assert.Equal(("Hornbæk Havn", 8.0), (storage.LoadSettings().HarbourName, storage.LoadSettings().MaxWindMs));

            storage.SaveState(new NotificationState { NoticesBaselined = true, SeenNoticeIds = { "NW-1-26" } });
            Assert.Equal(new[] { "NW-1-26" }, storage.LoadState().SeenNoticeIds);

            File.WriteAllText(Path.Combine(folder, "settings.json"), "ikke json");
            Assert.Equal("Snekkersten Havn", storage.LoadSettings().HarbourName);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static Snapshot SnapshotWith(IReadOnlyList<Notice>? notices, params SailingWindow[] windows) => new()
    {
        FetchedAt = Now,
        Harbour = Harbours.Default,
        Limits = Default,
        Forecast = new[] { Row(1, 6) },
        Notices = notices,
        Windows = windows,
    };

    private static Notice Warning(string id, double km) => new(id, "NW", "LOCAL_WARNING", $"Advarsel {id}", km, Now);

    [Fact]
    public void Announces_a_new_warning_but_not_the_ones_that_were_there_from_the_start()
    {
        var settings = new Settings();
        var state = new NotificationState();
        Assert.Empty(NotificationPlanner.Plan(SnapshotWith(new[] { Warning("A", 3) }), settings, state, Now, TimeZoneInfo.Utc));
        Assert.True(state.NoticesBaselined);

        var toasts = NotificationPlanner.Plan(SnapshotWith(new[] { Warning("A", 3), Warning("B", 0.4) }), settings, state, Now, TimeZoneInfo.Utc);
        Assert.Equal(new Toast("Ny advarsel · under 1 km fra Snekkersten Havn", "Advarsel B"), Assert.Single(toasts));
        Assert.Empty(NotificationPlanner.Plan(SnapshotWith(new[] { Warning("A", 3), Warning("B", 0.4) }), settings, state, Now, TimeZoneInfo.Utc));

        // A failed fetch neither announces nor forgets anything.
        Assert.Empty(NotificationPlanner.Plan(SnapshotWith(null), settings, state, Now, TimeZoneInfo.Utc));
        Assert.Equal(new[] { "B", "A" }, state.SeenNoticeIds);
    }

    [Fact]
    public void Announces_a_sailing_window_once_even_if_the_forecast_shifts_it()
    {
        var settings = new Settings();
        var state = new NotificationState();
        var window = new SailingWindow(RunStart.AddHours(24), RunStart.AddHours(30), 6, 7, 10, 0.6);

        var toast = Assert.Single(NotificationPlanner.Plan(SnapshotWith(new List<Notice>(), window), settings, state, Now, TimeZoneInfo.Utc));
        Assert.Equal("Sejlvindue i morgen 09:00–15:00", toast.Title);
        Assert.Equal("Snekkersten Havn: vind op til 7 m/s, stød op til 10 m/s, bølger op til 0,6 m.", toast.Text);

        var shifted = window with { From = RunStart.AddHours(25), To = RunStart.AddHours(31) };
        Assert.Empty(NotificationPlanner.Plan(SnapshotWith(new List<Notice>(), shifted), settings, state, Now, TimeZoneInfo.Utc));

        var tooFar = new SailingWindow(RunStart.AddHours(40), RunStart.AddHours(44), 4, 5, 8, null);
        Assert.Empty(NotificationPlanner.Plan(SnapshotWith(new List<Notice>(), tooFar), settings, state, Now, TimeZoneInfo.Utc));

        var ongoing = new SailingWindow(RunStart, RunStart.AddHours(4), 4, 5, 8, null);
        var now = Assert.Single(NotificationPlanner.Plan(SnapshotWith(new List<Notice>(), ongoing), settings, state, Now, TimeZoneInfo.Utc));
        Assert.Equal("Sejlvejr nu", now.Title);
        Assert.StartsWith("Snekkersten Havn: inden for dine grænser frem til 13:00", now.Text);
    }

    [Fact]
    public void Stays_quiet_when_notifications_are_switched_off()
    {
        var settings = new Settings { NotifyWindows = false, NotifyWarnings = false };
        var state = new NotificationState { NoticesBaselined = true };
        var window = new SailingWindow(RunStart.AddHours(24), RunStart.AddHours(30), 6, 7, 10, 0.6);
        Assert.Empty(NotificationPlanner.Plan(SnapshotWith(new[] { Warning("C", 2) }, window), settings, state, Now, TimeZoneInfo.Utc));
        Assert.Single(state.NotifiedWindows);
        Assert.Contains("C", state.SeenNoticeIds);
    }
}
