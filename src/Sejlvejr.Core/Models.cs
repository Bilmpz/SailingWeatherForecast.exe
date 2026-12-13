namespace Sejlvejr.Core;

public static class AppInfo
{
    public const string Version = "1.0.0";
    public const string RepoUrl = "https://github.com/Bilmpz/sejlvejr.exe";
    public static string UserAgent => $"sejlvejr/{Version} (+{RepoUrl})";
}

public sealed record Harbour(string Name, double Latitude, double Longitude);

public sealed record Limits(double MaxWindMs, double MaxGustMs, double MaxWaveM);

/// <summary>One hour of forecast. Directions are where the wind comes from.</summary>
public sealed record HourRow(
    DateTimeOffset Time,
    double? WindMs,
    double? WindDir,
    double? GustMs,
    double? TempC,
    double? WaveM,
    double? SeaLevelCm);

/// <summary>An unbroken stretch where every hour is inside the limits. <see cref="Hours"/> is the span from first to last hour.</summary>
public sealed record SailingWindow(
    DateTimeOffset From,
    DateTimeOffset To,
    int Hours,
    double? MaxWindMs,
    double? MaxGustMs,
    double? MaxWaveM);

public enum ConditionSource
{
    Measured,
    Forecast,
}

/// <summary>The wind right now: measured at a nearby DMI station when possible, otherwise the model's current hour.</summary>
public sealed record CurrentWind(
    double WindMs,
    double? GustMs,
    double? WindDir,
    double? TempC,
    ConditionSource Source,
    string? StationName,
    double? StationDistanceKm,
    DateTimeOffset ValidAt);

/// <summary>Measured sea level at a tide gauge, in cm relative to <see cref="Reference"/>.</summary>
public sealed record WaterLevel(
    string StationName,
    double DistanceKm,
    double ValueCm,
    string Reference,
    DateTimeOffset ObservedAt,
    double? Change3hCm);

public sealed record Notice(
    string Id,
    string MainType,
    string? Type,
    string Title,
    double? DistanceKm,
    DateTimeOffset? PublishedAt);

public enum WindStatus
{
    Unknown,
    Ok,
    Near,
    Over,
}

public sealed record Snapshot
{
    public required DateTimeOffset FetchedAt { get; init; }
    public required Harbour Harbour { get; init; }
    public required Limits Limits { get; init; }
    public CurrentWind? Current { get; init; }
    public IReadOnlyList<HourRow> Forecast { get; init; } = Array.Empty<HourRow>();
    public double? WaveM { get; init; }
    public WaterLevel? Water { get; init; }
    public double? SeaLevelForecastCm { get; init; }
    public IReadOnlyList<SailingWindow> Windows { get; init; } = Array.Empty<SailingWindow>();
    /// <summary>Warnings inside the radius, nearest first. Null when Niord could not be reached.</summary>
    public IReadOnlyList<Notice>? Notices { get; init; }
    public WindStatus Status { get; init; } = WindStatus.Unknown;
    /// <summary>Sources that failed, in words.</summary>
    public IReadOnlyList<string> Problems { get; init; } = Array.Empty<string>();
}

public sealed class Settings
{
    public string HarbourName { get; set; } = Harbours.Default.Name;
    public double Latitude { get; set; } = Harbours.Default.Latitude;
    public double Longitude { get; set; } = Harbours.Default.Longitude;
    public double MaxWindMs { get; set; } = 10;
    public double MaxGustMs { get; set; } = 14;
    public double MaxWaveM { get; set; } = 1.0;
    public int MinWindowHours { get; set; } = 2;
    public double WarningRadiusKm { get; set; } = 15;
    public bool NotifyWindows { get; set; } = true;
    public bool NotifyWarnings { get; set; } = true;
    public int RefreshMinutes { get; set; } = 15;

    public Limits Limits => new(MaxWindMs, MaxGustMs, MaxWaveM);
    public Harbour Harbour => new(HarbourName, Latitude, Longitude);

    /// <summary>Puts every value inside a sensible range, so a hand-edited file cannot break the app.</summary>
    public Settings Normalized()
    {
        static double Clamp(double value, double min, double max, double fallback) =>
            double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

        return new Settings
        {
            HarbourName = string.IsNullOrWhiteSpace(HarbourName) ? Harbours.Default.Name : HarbourName.Trim(),
            Latitude = Clamp(Latitude, 53, 59, Harbours.Default.Latitude),
            Longitude = Clamp(Longitude, 3, 17, Harbours.Default.Longitude),
            MaxWindMs = Clamp(MaxWindMs, 1, 40, 10),
            MaxGustMs = Clamp(MaxGustMs, 1, 60, 14),
            MaxWaveM = Clamp(MaxWaveM, 0.1, 10, 1.0),
            MinWindowHours = Math.Clamp(MinWindowHours, 1, 12),
            WarningRadiusKm = Clamp(WarningRadiusKm, 1, 100, 15),
            NotifyWindows = NotifyWindows,
            NotifyWarnings = NotifyWarnings,
            RefreshMinutes = Math.Clamp(RefreshMinutes, 5, 120),
        };
    }
}

public static class Harbours
{
    public static readonly Harbour Default = new("Snekkersten Havn", 56.0079, 12.5889);

    public static readonly IReadOnlyList<Harbour> Presets = new[]
    {
        Default,
        new Harbour("Helsingør Nordhavn", 56.0433, 12.6150),
        new Harbour("Hornbæk Havn", 56.0945, 12.4570),
    };
}
