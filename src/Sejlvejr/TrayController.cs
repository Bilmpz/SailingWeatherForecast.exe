using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using Sejlvejr.Core;
using Forms = System.Windows.Forms;

namespace Sejlvejr;

/// <summary>The icon by the clock: refreshes on a timer, redraws itself, shows the flyout and the notifications.</summary>
internal sealed class TrayController : IDisposable
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromHours(2);

    private readonly Storage storage;
    private readonly WeatherService service = new(new HttpJsonFetcher().GetAsync);
    private readonly Forms.NotifyIcon notifyIcon = new();
    private readonly DispatcherTimer timer = new();
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly FlyoutWindow flyout = new();
    private readonly Forms.ToolStripMenuItem autostartItem;

    private Settings settings;
    private NotificationState state;
    private Snapshot? latest;
    private string? lastError;
    private bool refreshing;
    private bool settingsOpen;
    private Icon? icon;
    private IntPtr iconHandle = IntPtr.Zero;

    public TrayController(Storage storage)
    {
        this.storage = storage;
        var firstRun = !storage.SettingsExist;
        settings = storage.LoadSettings();
        state = storage.LoadState();
        if (firstRun)
        {
            storage.SaveSettings(settings);
            Autostart.Set(true);
        }

        autostartItem = new Forms.ToolStripMenuItem("Start med Windows") { CheckOnClick = true };
        autostartItem.CheckedChanged += (_, _) => Autostart.Set(autostartItem.Checked);
        notifyIcon.ContextMenuStrip = BuildMenu();
        notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ToggleFlyout();
        };
        notifyIcon.BalloonTipClicked += (_, _) => ShowFlyout();
        SetIcon(WindStatus.Unknown, null);
        notifyIcon.Text = "Sejlvejr – henter data …";
        notifyIcon.Visible = true;

        flyout.RefreshRequested += (_, _) => _ = RefreshAsync();
        flyout.SettingsRequested += (_, _) => OpenSettings();

        timer.Interval = TimeSpan.FromMinutes(settings.RefreshMinutes);
        timer.Tick += (_, _) => _ = RefreshAsync();
        timer.Start();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        if (firstRun)
        {
            notifyIcon.ShowBalloonTip(
                8000,
                "Sejlvejr kører ved uret",
                $"Ikonet viser vinden ved {settings.HarbourName} i m/s. Klik for detaljer, højreklik for indstillinger.",
                Forms.ToolTipIcon.None);
        }
        _ = RefreshAsync();
    }

    private Forms.ContextMenuStrip BuildMenu()
    {
        var menu = new Forms.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        var show = new Forms.ToolStripMenuItem("Vis sejlvejr", null, (_, _) => ShowFlyout());
        show.Font = new Font(show.Font, FontStyle.Bold);
        menu.Items.Add(show);
        menu.Items.Add(new Forms.ToolStripMenuItem("Opdatér nu", null, (_, _) => _ = RefreshAsync()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Indstillinger …", null, (_, _) => OpenSettings()));
        menu.Items.Add(autostartItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Afslut", null, (_, _) => System.Windows.Application.Current.Shutdown()));
        menu.Opening += (_, _) => autostartItem.Checked = Autostart.IsEnabled();
        return menu;
    }

    private async Task RefreshAsync()
    {
        if (refreshing) return;
        refreshing = true;
        if (flyout.IsVisible) RenderFlyout();
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var snapshot = await service.GetSnapshotAsync(settings, DateTimeOffset.Now, cancel.Token);
            latest = snapshot;
            lastError = null;
            foreach (var problem in snapshot.Problems) storage.Log(problem);

            var toasts = NotificationPlanner.Plan(snapshot, settings, state, DateTimeOffset.Now, TimeZoneInfo.Local);
            storage.SaveState(state);
            ShowToasts(toasts);
        }
        catch (Exception error)
        {
            lastError = error is OperationCanceledException ? "Kilderne svarede ikke i tide." : error.Message;
            storage.Log(error.ToString());
        }
        finally
        {
            refreshing = false;
            UpdateIcon();
            if (flyout.IsVisible) RenderFlyout();
        }
    }

    private bool IsStale => latest is null || DateTimeOffset.Now - latest.FetchedAt > StaleAfter;

    private void UpdateIcon()
    {
        var current = IsStale ? null : latest?.Current;
        SetIcon(IsStale ? WindStatus.Unknown : latest!.Status, current?.WindMs);
        notifyIcon.Text = Format.Truncate(TooltipText(), 127);
    }

    private string TooltipText()
    {
        if (latest?.Current is not { } current || IsStale)
        {
            return $"{settings.HarbourName}\n{lastError ?? "Ingen aktuelle vinddata"}";
        }
        var lines = new List<string> { settings.HarbourName };
        var direction = current.WindDir is double dir ? $" fra {Units.Compass(dir)}" : "";
        var gust = current.GustMs is double g ? $", stød {Format.Num(g)}" : "";
        lines.Add($"Vind {Format.Num(current.WindMs)} m/s{direction}{gust}");
        var extra = new List<string>();
        if (current.TempC is double temp) extra.Add($"{Format.Num(temp)} °C");
        if (latest.Water is { } water) extra.Add($"vandstand {Format.Signed(water.ValueCm)} cm");
        else if (latest.SeaLevelForecastCm is double level) extra.Add($"vandstand {Format.Signed(level)} cm");
        if (extra.Count > 0) lines.Add(string.Join(" · ", extra));
        return string.Join("\n", lines);
    }

    private void SetIcon(WindStatus status, double? windMs)
    {
        var newIcon = TrayIconRenderer.Render(status, windMs, out var newHandle);
        notifyIcon.Icon = newIcon;
        icon?.Dispose();
        if (iconHandle != IntPtr.Zero) TrayIconRenderer.DestroyIcon(iconHandle);
        icon = newIcon;
        iconHandle = newHandle;
    }

    private void ShowToasts(IReadOnlyList<Toast> toasts)
    {
        if (toasts.Count == 0) return;
        var title = toasts.Count == 1 ? toasts[0].Title : $"Sejlvejr: {toasts.Count} nyheder";
        var text = toasts.Count == 1 ? toasts[0].Text : string.Join("\n", toasts.Select(t => t.Title));
        notifyIcon.ShowBalloonTip(10000, Format.Truncate(title, 63), Format.Truncate(text, 255), Forms.ToolTipIcon.None);
    }

    private void RenderFlyout() => flyout.Render(latest, settings, lastError, refreshing, IsStale);

    private void ToggleFlyout()
    {
        if (flyout.IsVisible)
        {
            flyout.Hide();
            return;
        }
        // A click on the icon first closes an open flyout (it loses focus); don't open it again straight away.
        if (DateTime.UtcNow - flyout.HiddenAt < TimeSpan.FromMilliseconds(400)) return;
        ShowFlyout();
    }

    private void ShowFlyout()
    {
        RenderFlyout();
        flyout.ShowNearTray();
    }

    private void OpenSettings()
    {
        if (settingsOpen) return;
        settingsOpen = true;
        flyout.Hide();
        try
        {
            var window = new SettingsWindow(settings, Autostart.IsEnabled());
            if (window.ShowDialog() != true) return;

            var moved = window.Result.Latitude != settings.Latitude || window.Result.Longitude != settings.Longitude;
            settings = window.Result.Normalized();
            storage.SaveSettings(settings);
            Autostart.Set(window.StartWithWindows);
            if (moved)
            {
                // New harbour: the warnings there are not "new", and old windows no longer apply.
                state = new NotificationState();
                storage.SaveState(state);
            }
            timer.Interval = TimeSpan.FromMinutes(settings.RefreshMinutes);
            _ = RefreshAsync();
        }
        finally
        {
            settingsOpen = false;
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) dispatcher.BeginInvoke(new Action(() => _ = RefreshAsync()));
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        dispatcher.BeginInvoke(new Action(() =>
        {
            Theme.Apply(System.Windows.Application.Current.Resources, Theme.IsDark());
            if (flyout.IsVisible) RenderFlyout();
        }));
    }

    public void Dispose()
    {
        timer.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        notifyIcon.Visible = false;
        notifyIcon.Dispose();
        flyout.Close();
        icon?.Dispose();
        if (iconHandle != IntPtr.Zero) TrayIconRenderer.DestroyIcon(iconHandle);
    }
}
