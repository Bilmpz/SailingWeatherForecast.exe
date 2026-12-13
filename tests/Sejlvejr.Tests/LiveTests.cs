using Sejlvejr.Core;
using Xunit.Abstractions;

namespace Sejlvejr.Tests;

/// <summary>
/// Real requests to DMI and Niord for Snekkersten Havn. Not part of the normal run:
/// dotnet test --filter "Category=Live"
/// </summary>
[Trait("Category", "Live")]
public class LiveTests
{
    private readonly ITestOutputHelper output;

    public LiveTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    [Fact]
    public async Task Fetches_real_data_for_Snekkersten_Havn()
    {
        var service = new WeatherService(new HttpJsonFetcher().GetAsync);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var snapshot = await service.GetSnapshotAsync(new Settings(), DateTimeOffset.Now, cancel.Token);

        var zone = TimeZoneInfo.Local;
        var current = snapshot.Current;
        output.WriteLine(current is null
            ? "Vind nu: MANGLER"
            : $"Vind nu: {Format.Num(current.WindMs, 1)} m/s fra {(current.WindDir is double d ? Units.Compass(d) : "?")}, stød {current.GustMs?.ToString("0.0") ?? "?"}, " +
              $"{current.TempC?.ToString("0.0") ?? "?"} °C · {current.Source} {current.StationName} {Format.Clock(current.ValidAt, zone)}");
        output.WriteLine(snapshot.Water is { } water
            ? $"Vandstand: {Format.Signed(water.ValueCm)} cm ift. {water.Reference} ved {water.StationName} ({Format.Num(water.DistanceKm)} km), {Format.Clock(water.ObservedAt, zone)}"
            : $"Vandstand målt: MANGLER · prognose {snapshot.SeaLevelForecastCm?.ToString("0") ?? "MANGLER"} cm");
        output.WriteLine($"Bølger nu: {snapshot.WaveM?.ToString("0.0") ?? "MANGLER"} m");
        output.WriteLine($"Prognose: {snapshot.Forecast.Count} timer, vind i {snapshot.Forecast.Count(r => r.WindMs is not null)}, bølger i {snapshot.Forecast.Count(r => r.WaveM is not null)}, vandstand i {snapshot.Forecast.Count(r => r.SeaLevelCm is not null)}");
        foreach (var row in snapshot.Forecast.Where((_, i) => i % 12 == 0))
        {
            output.WriteLine($"  {Format.Clock(row.Time, zone)}: vind {row.WindMs:0.0} m/s fra {row.WindDir:0}°, stød {row.GustMs:0.0}, {row.TempC:0.0} °C, bølger {row.WaveM:0.0} m, vandstand {row.SeaLevelCm:0} cm");
        }
        output.WriteLine($"Sejlvinduer: {snapshot.Windows.Count} · status {snapshot.Status}");
        output.WriteLine($"Advarsler inden for {Format.Num(new Settings().WarningRadiusKm)} km: {snapshot.Notices?.Count.ToString() ?? "MANGLER"}");
        foreach (var notice in snapshot.Notices?.Take(3) ?? Enumerable.Empty<Notice>()) output.WriteLine($"  {notice.Id}: {notice.Title} ({notice.DistanceKm:0.0} km)");
        foreach (var problem in snapshot.Problems) output.WriteLine($"PROBLEM: {problem}");

        Assert.NotNull(current);
        Assert.InRange(current!.WindMs, 0, 40);
        if (current.TempC is double temp) Assert.InRange(temp, -25, 35);
        Assert.True(snapshot.Forecast.Count >= 24, "under 24 timers prognose");
        Assert.True(snapshot.Forecast.Count(r => r.WindMs is not null) >= 24, "vind mangler i prognosen");
        Assert.All(snapshot.Forecast.Where(r => r.TempC is not null), r => Assert.InRange(r.TempC!.Value, -25, 35));
        Assert.All(snapshot.Forecast.Where(r => r.SeaLevelCm is not null), r => Assert.InRange(r.SeaLevelCm!.Value, -200, 250));
        Assert.NotNull(snapshot.Notices);
        Assert.True(snapshot.Water is not null || snapshot.SeaLevelForecastCm is not null, "hverken målt eller forventet vandstand");
    }
}
