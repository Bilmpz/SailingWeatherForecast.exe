namespace Sejlvejr.Core;

public sealed record AssessedHour(HourRow Row, bool Ok, IReadOnlyList<string> Reasons);

public static class Assessment
{
    /// <summary>Share of a limit from where the status turns amber.</summary>
    public const double NearShare = 0.8;

    /// <summary>Checks each hour against the limits. An hour without wind data never counts as fine.</summary>
    public static IReadOnlyList<AssessedHour> Assess(IReadOnlyList<HourRow> rows, Limits limits) =>
        rows.Select(row =>
        {
            var reasons = new List<string>();
            if (row.WindMs is null) reasons.Add("vind ukendt");
            else if (row.WindMs > limits.MaxWindMs) reasons.Add("vind");
            if (row.GustMs > limits.MaxGustMs) reasons.Add("vindstød");
            if (row.WaveM > limits.MaxWaveM) reasons.Add("bølger");
            return new AssessedHour(row, reasons.Count == 0, reasons);
        }).ToList();

    /// <summary>Unbroken stretches where every hour is inside the limits, spanning at least <paramref name="minHours"/>.</summary>
    public static IReadOnlyList<SailingWindow> FindWindows(IReadOnlyList<AssessedHour> assessed, int minHours)
    {
        var windows = new List<SailingWindow>();
        var run = new List<HourRow>();

        void Close()
        {
            if (run.Count - 1 >= minHours)
            {
                windows.Add(new SailingWindow(
                    run[0].Time,
                    run[^1].Time,
                    run.Count - 1,
                    MaxOf(run.Select(r => r.WindMs)),
                    MaxOf(run.Select(r => r.GustMs)),
                    MaxOf(run.Select(r => r.WaveM))));
            }
            run.Clear();
        }

        foreach (var hour in assessed)
        {
            var adjacent = run.Count == 0 || hour.Row.Time - run[^1].Time == TimeSpan.FromHours(1);
            if (!hour.Ok || !adjacent) Close();
            if (hour.Ok) run.Add(hour.Row);
        }
        Close();
        return windows;
    }

    private static double? MaxOf(IEnumerable<double?> values)
    {
        var present = values.Where(v => v is not null).Select(v => v!.Value).ToList();
        return present.Count > 0 ? present.Max() : null;
    }

    public static WindStatus Status(double? wind, double? gust, double? wave, Limits limits)
    {
        if (wind is not double w) return WindStatus.Unknown;
        if (w > limits.MaxWindMs || gust > limits.MaxGustMs || wave > limits.MaxWaveM) return WindStatus.Over;
        if (w >= limits.MaxWindMs * NearShare || gust >= limits.MaxGustMs * NearShare || wave >= limits.MaxWaveM * NearShare) return WindStatus.Near;
        return WindStatus.Ok;
    }

    /// <summary>What is above the limits right now, e.g. "vind 12 m/s", in words.</summary>
    public static IReadOnlyList<string> OverLimits(double? wind, double? gust, double? wave, Limits limits)
    {
        var reasons = new List<string>();
        if (wind > limits.MaxWindMs) reasons.Add($"vind {Format.Num(wind!.Value)} m/s");
        if (gust > limits.MaxGustMs) reasons.Add($"stød {Format.Num(gust!.Value)} m/s");
        if (wave > limits.MaxWaveM) reasons.Add($"bølger {Format.Num(wave!.Value, 1)} m");
        return reasons;
    }
}
