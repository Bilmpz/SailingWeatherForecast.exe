namespace Sejlvejr.Core;

public sealed class NotifiedWindow
{
    public DateTimeOffset From { get; set; }
    public DateTimeOffset To { get; set; }
}

/// <summary>What has already been notified, so the same window or warning is only announced once. Saved between runs.</summary>
public sealed class NotificationState
{
    public bool NoticesBaselined { get; set; }
    public List<string> SeenNoticeIds { get; set; } = new();
    public List<NotifiedWindow> NotifiedWindows { get; set; } = new();
}

public sealed record Toast(string Title, string Text);

public static class NotificationPlanner
{
    public const int MaxSeenIds = 500;
    public static readonly TimeSpan WindowLookahead = TimeSpan.FromHours(24);

    /// <summary>
    /// Decides which notifications a new snapshot calls for, and records them in <paramref name="state"/>.
    /// Warnings that exist the first time are taken as known, so a fresh install does not flood the screen.
    /// A sailing window counts as new only if it does not overlap one already announced, so a forecast that
    /// shifts by an hour does not announce the same window again.
    /// </summary>
    public static IReadOnlyList<Toast> Plan(Snapshot snapshot, Settings settings, NotificationState state, DateTimeOffset now, TimeZoneInfo zone)
    {
        var toasts = new List<Toast>();
        var harbour = snapshot.Harbour.Name;

        if (snapshot.Notices is { } notices)
        {
            var seen = new HashSet<string>(state.SeenNoticeIds);
            var fresh = notices.Where(n => !seen.Contains(n.Id)).ToList();
            if (state.NoticesBaselined && settings.NotifyWarnings)
            {
                foreach (var notice in fresh.Take(3))
                {
                    var distance = notice.DistanceKm is double d ? (d < 1 ? "under 1 km" : $"{Format.Num(d)} km") : "i området";
                    toasts.Add(new Toast($"Ny advarsel · {distance} fra {harbour}", notice.Title));
                }
                if (fresh.Count > 3) toasts.Add(new Toast($"{fresh.Count - 3} advarsler mere", $"Inden for {Format.Num(settings.WarningRadiusKm)} km af {harbour}"));
            }
            state.SeenNoticeIds = fresh.Select(n => n.Id).Concat(state.SeenNoticeIds).Distinct().Take(MaxSeenIds).ToList();
            state.NoticesBaselined = true;
        }

        state.NotifiedWindows.RemoveAll(w => w.To < now - TimeSpan.FromDays(2));
        foreach (var window in snapshot.Windows.Where(w => w.To > now && w.From <= now + WindowLookahead))
        {
            var known = state.NotifiedWindows.Any(n => n.From <= window.To && window.From <= n.To);
            if (known) continue;
            state.NotifiedWindows.Add(new NotifiedWindow { From = window.From, To = window.To });
            if (!settings.NotifyWindows) continue;

            var details = $"vind op til {Format.Num(window.MaxWindMs ?? 0)} m/s" +
                (window.MaxGustMs is double gust ? $", stød op til {Format.Num(gust)} m/s" : "") +
                (window.MaxWaveM is double wave ? $", bølger op til {Format.Num(wave, 1)} m" : "");
            toasts.Add(window.From <= now
                ? new Toast("Sejlvejr nu", $"{harbour}: inden for dine grænser frem til {Format.Clock(window.To, zone)} – {details}.")
                : new Toast($"Sejlvindue {Format.Span(window.From, window.To, now, zone)}", $"{harbour}: {details}."));
        }
        return toasts;
    }
}
