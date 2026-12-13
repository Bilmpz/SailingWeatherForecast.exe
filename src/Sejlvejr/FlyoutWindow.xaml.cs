using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Sejlvejr.Core;

namespace Sejlvejr;

/// <summary>The panel that opens above the icon, in the style of Windows 11's own flyouts.</summary>
public partial class FlyoutWindow : Window
{
    private const int ChartHours = 12;

    public FlyoutWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => HideFlyout();
        KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) HideFlyout();
        };
    }

    public event EventHandler? RefreshRequested;
    public event EventHandler? SettingsRequested;

    /// <summary>When the flyout last closed, so a click on the icon that closed it does not reopen it.</summary>
    public DateTime HiddenAt { get; private set; } = DateTime.MinValue;

    private void HideFlyout()
    {
        if (!IsVisible) return;
        Hide();
        HiddenAt = DateTime.UtcNow;
    }

    /// <summary>Opens in the bottom-right corner of the work area, just above the taskbar.</summary>
    public void ShowNearTray()
    {
        var area = SystemParameters.WorkArea;
        Opacity = 0;
        Left = area.Right - Width;
        Top = area.Bottom - 200;
        Show();
        UpdateLayout();
        Left = area.Right - ActualWidth;
        Top = area.Bottom - ActualHeight;
        Opacity = 1;
        Activate();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke(this, EventArgs.Empty);

    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);

    private Brush Resource(string key) => (Brush)FindResource(key);

    public void Render(Snapshot? snapshot, Settings settings, string? error, bool refreshing, bool stale)
    {
        var zone = TimeZoneInfo.Local;
        var now = DateTimeOffset.Now;
        var dark = Theme.IsDark();
        var limits = settings.Limits;

        HarbourText.Text = settings.HarbourName;
        UpdatedText.Text = refreshing ? "Opdaterer …" : snapshot is null ? "" : $"Opdateret {Format.Clock(snapshot.FetchedAt, zone)}";

        var current = stale ? null : snapshot?.Current;
        if (current is null)
        {
            WindValue.Text = "–";
            WindDetail.Text = error ?? (refreshing ? "Henter data fra DMI …" : "Ingen aktuelle vinddata");
            WindSource.Text = "";
            WindArrow.Visibility = Visibility.Hidden;
        }
        else
        {
            WindValue.Text = Format.Num(current.WindMs);
            var direction = current.WindDir is double from ? $"Fra {Units.Compass(from)} · " : "";
            WindDetail.Text = $"{direction}{Format.Num(Units.ToKnots(current.WindMs))} knob · {Units.Beaufort(current.WindMs)} Bft, {Units.BeaufortName(current.WindMs)}";
            WindSource.Text = current.Source == ConditionSource.Measured
                ? $"Målt ved {current.StationName} kl. {Format.Clock(current.ValidAt, zone)}"
                : $"DMI-model for {settings.HarbourName} kl. {Format.Clock(current.ValidAt, zone)}";
            WindArrow.Visibility = current.WindDir is null ? Visibility.Hidden : Visibility.Visible;
            ArrowRotation.Angle = ((current.WindDir ?? 0) + 180) % 360;
        }

        var status = stale || snapshot is null ? WindStatus.Unknown : snapshot.Status;
        Theme.ApplyStatus(Resources, status, dark);
        StatusText.Text = StatusLine(status, snapshot, current, limits);

        GustValue.Text = current?.GustMs is double gust ? $"{Format.Num(gust)} m/s" : "–";
        GustSub.Text = current?.GustMs is double gustKn ? $"{Format.Num(Units.ToKnots(gustKn))} knob" : "";
        TempValue.Text = current?.TempC is double temp ? $"{Format.Num(temp)} °C" : "–";
        TempSub.Text = current?.TempC is null ? "" : "luften";

        if (snapshot?.Water is { } water)
        {
            WaterValue.Text = $"{Format.Signed(water.ValueCm)} cm";
            var change = water.Change3hCm is double c && Math.Abs(c) >= 1
                ? $" · {(c > 0 ? "stiger" : "falder")} {Format.Num(Math.Abs(c))} cm/3 t"
                : "";
            WaterSub.Text = $"{water.StationName}{change}";
            WaterSub.ToolTip = $"Målt {Format.Clock(water.ObservedAt, zone)} ved {water.StationName}, {Format.Num(water.DistanceKm)} km væk, ift. {water.Reference}";
        }
        else if (snapshot?.SeaLevelForecastCm is double level)
        {
            WaterValue.Text = $"{Format.Signed(level)} cm";
            WaterSub.Text = "prognose, ift. middel";
            WaterSub.ToolTip = null;
        }
        else
        {
            WaterValue.Text = "–";
            WaterSub.Text = "";
            WaterSub.ToolTip = null;
        }

        WaveValue.Text = snapshot?.WaveM is double wave ? $"{Format.Num(wave, 1)} m" : "–";
        WaveSub.Text = snapshot?.WaveM is null ? "" : "bølgehøjde, prognose";

        DrawChart(snapshot?.Forecast.Take(ChartHours + 1).ToList() ?? new List<HourRow>(), limits, dark);
        WindowText.Text = WindowLine(snapshot, settings, now, zone);
        RenderWarnings(snapshot, settings);

        var problems = snapshot?.Problems.Count ?? 0;
        SourceText.Text = "DMI og Niord · vejledende, ikke til navigation" + (problems > 0 ? $" · {problems} kilde{(problems == 1 ? "" : "r")} mangler" : "");
        SourceText.ToolTip = problems > 0 ? string.Join("\n", snapshot!.Problems) : null;
    }

    private static string StatusLine(WindStatus status, Snapshot? snapshot, CurrentWind? current, Limits limits)
    {
        var limitsText = $"vind {Format.Num(limits.MaxWindMs)}, stød {Format.Num(limits.MaxGustMs)} m/s, bølger {Format.Num(limits.MaxWaveM, 1)} m";
        return status switch
        {
            WindStatus.Ok => $"Inden for dine grænser ({limitsText})",
            WindStatus.Near => $"Tæt på dine grænser ({limitsText})",
            WindStatus.Over => "Over din grænse: " + string.Join(", ", Assessment.OverLimits(current?.WindMs, current?.GustMs, snapshot?.WaveM, limits)),
            _ => "Ingen aktuelle data",
        };
    }

    private static string WindowLine(Snapshot? snapshot, Settings settings, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (snapshot is null || snapshot.Forecast.Count == 0) return "Ingen prognose endnu.";
        var next = snapshot.Windows.FirstOrDefault(window => window.To > now);
        if (next is null) return $"Ingen periode på mindst {settings.MinWindowHours} timer inden for dine grænser de næste {WeatherService.ForecastHours} timer.";
        var spanText = Format.Span(next.From, next.To, now, zone);
        var span = next.From <= now ? $"Nu og frem til {Format.Clock(next.To, zone)}" : char.ToUpper(spanText[0]) + spanText[1..];
        var wind = next.MaxWindMs is double maxWind ? $" · vind op til {Format.Num(maxWind)} m/s" : "";
        var later = snapshot.Windows.Count(window => window.To > now) - 1;
        return $"{span}{wind}" + (later > 0 ? $" (+{later} senere)" : "");
    }

    private void RenderWarnings(Snapshot? snapshot, Settings settings)
    {
        WarningsPanel.Children.Clear();
        WarningsTitle.Text = $"Advarsler inden for {Format.Num(settings.WarningRadiusKm)} km";
        if (snapshot?.Notices is not { } notices)
        {
            WarningsPanel.Children.Add(TextLine(snapshot is null ? "" : "Kunne ikke hentes lige nu.", secondary: true));
            return;
        }
        if (notices.Count == 0)
        {
            WarningsPanel.Children.Add(TextLine("Ingen aktive advarsler.", secondary: true));
            return;
        }
        foreach (var notice in notices.Take(3))
        {
            var distance = notice.DistanceKm is double d ? (d < 1 ? "under 1 km" : $"{Format.Num(d)} km") : "";
            var block = TextLine(notice.Title, secondary: false);
            block.ToolTip = $"{notice.Id} · {distance}";
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var distanceText = TextLine(distance, secondary: true);
            distanceText.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(distanceText, Dock.Right);
            row.Children.Add(distanceText);
            row.Children.Add(block);
            WarningsPanel.Children.Add(row);
        }
        if (notices.Count > 3) WarningsPanel.Children.Add(TextLine($"+{notices.Count - 3} flere", secondary: true));
    }

    private TextBlock TextLine(string text, bool secondary) => new()
    {
        Text = text,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Foreground = Resource(secondary ? "TextSecondary" : "TextPrimary"),
        FontSize = secondary ? 12 : 13,
    };

    /// <summary>Bars for the mean wind, coloured by status, a tick for the gust, and a dashed line at the wind limit.</summary>
    private void DrawChart(IReadOnlyList<HourRow> rows, Limits limits, bool dark)
    {
        Chart.Children.Clear();
        if (rows.Count == 0) return;

        const double labelHeight = 16;
        var width = Chart.Width;
        var plotHeight = Chart.Height - labelHeight;
        var top = Math.Max(limits.MaxGustMs, rows.Max(r => Math.Max(r.WindMs ?? 0, r.GustMs ?? 0))) * 1.1;
        double Y(double value) => plotHeight - Math.Min(value, top) / top * plotHeight;

        var slot = width / rows.Count;
        var barWidth = Math.Max(4, slot * 0.55);
        var gustBrush = Resource("TextSecondary");
        var labelBrush = Resource("TextSecondary");

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var x = i * slot + (slot - barWidth) / 2;
            if (row.WindMs is double wind)
            {
                var status = Assessment.Status(wind, row.GustMs, row.WaveM, limits);
                var bar = new Rectangle
                {
                    Width = barWidth,
                    Height = Math.Max(2, plotHeight - Y(wind)),
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = new SolidColorBrush(Theme.StatusColor(status, dark)),
                    ToolTip = $"{Format.Clock(row.Time, TimeZoneInfo.Local)}: {Format.Num(wind)} m/s" + (row.GustMs is double g ? $", stød {Format.Num(g)}" : ""),
                };
                Canvas.SetLeft(bar, x);
                Canvas.SetTop(bar, Y(wind));
                Chart.Children.Add(bar);
            }
            if (row.GustMs is double gust)
            {
                var tick = new Rectangle { Width = barWidth, Height = 2, Fill = gustBrush };
                Canvas.SetLeft(tick, x);
                Canvas.SetTop(tick, Y(gust) - 1);
                Chart.Children.Add(tick);
            }
            if (i % 3 == 0)
            {
                var label = new TextBlock
                {
                    Text = TimeZoneInfo.ConvertTime(row.Time, TimeZoneInfo.Local).ToString("HH"),
                    FontSize = 10,
                    Foreground = labelBrush,
                    Width = slot * 2,
                    TextAlignment = TextAlignment.Center,
                };
                Canvas.SetLeft(label, i * slot + slot / 2 - slot);
                Canvas.SetTop(label, plotHeight + 2);
                Chart.Children.Add(label);
            }
        }

        var limitLine = new Line
        {
            X1 = 0,
            X2 = width,
            Y1 = Y(limits.MaxWindMs),
            Y2 = Y(limits.MaxWindMs),
            Stroke = new SolidColorBrush(Theme.StatusColor(WindStatus.Over, dark)),
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 3, 3 },
            ToolTip = $"Din grænse: {Format.Num(limits.MaxWindMs)} m/s",
        };
        Chart.Children.Add(limitLine);
    }
}
