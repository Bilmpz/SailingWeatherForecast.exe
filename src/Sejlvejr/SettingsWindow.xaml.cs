using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Sejlvejr.Core;

namespace Sejlvejr;

public partial class SettingsWindow : Window
{
    private const string OwnPosition = "Egen position";
    private bool loading = true;

    public SettingsWindow(Settings current, bool startWithWindows)
    {
        InitializeComponent();
        Theme.ApplyTitleBar(this);
        Result = current;
        StartWithWindows = startWithWindows;

        PresetBox.ItemsSource = Harbours.Presets.Select(h => h.Name).Append(OwnPosition).ToList();
        var match = Harbours.Presets
            .Select((harbour, index) => (harbour, index))
            .FirstOrDefault(p => Math.Abs(p.harbour.Latitude - current.Latitude) < 0.0005 && Math.Abs(p.harbour.Longitude - current.Longitude) < 0.0005);
        PresetBox.SelectedIndex = match.harbour is null ? Harbours.Presets.Count : match.index;
        PresetBox.SelectionChanged += OnPresetChanged;

        NameBox.Text = current.HarbourName;
        LatBox.Text = Format.Coordinate(current.Latitude);
        LonBox.Text = Format.Coordinate(current.Longitude);
        WindBox.Text = Format.Num(current.MaxWindMs, 1);
        GustBox.Text = Format.Num(current.MaxGustMs, 1);
        WaveBox.Text = Format.Num(current.MaxWaveM, 1);
        HoursBox.Text = current.MinWindowHours.ToString(CultureInfo.InvariantCulture);
        RadiusBox.Text = Format.Num(current.WarningRadiusKm);
        NotifyWindowsBox.IsChecked = current.NotifyWindows;
        NotifyWarningsBox.IsChecked = current.NotifyWarnings;
        AutostartBox.IsChecked = startWithWindows;

        LatBox.TextChanged += OnPositionEdited;
        LonBox.TextChanged += OnPositionEdited;
        loading = false;
    }

    public Settings Result { get; private set; }
    public bool StartWithWindows { get; private set; }

    private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = PresetBox.SelectedIndex;
        if (index < 0 || index >= Harbours.Presets.Count) return;
        var harbour = Harbours.Presets[index];
        loading = true;
        NameBox.Text = harbour.Name;
        LatBox.Text = Format.Coordinate(harbour.Latitude);
        LonBox.Text = Format.Coordinate(harbour.Longitude);
        loading = false;
    }

    /// <summary>Typing a position by hand switches the list to "Egen position".</summary>
    private void OnPositionEdited(object sender, TextChangedEventArgs e)
    {
        if (!loading) PresetBox.SelectedIndex = Harbours.Presets.Count;
    }

    /// <summary>Accepts both "12,5" and "12.5".</summary>
    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var errors = new List<string>();

        double Read(TextBox box, string label, double min, double max)
        {
            if (TryNumber(box.Text, out var value) && value >= min && value <= max) return value;
            errors.Add($"{label} skal være et tal mellem {Format.Num(min, min % 1 == 0 ? 0 : 1)} og {Format.Num(max, max % 1 == 0 ? 0 : 1)}.");
            return min;
        }

        var lat = Read(LatBox, "Breddegrad", 53, 59);
        var lon = Read(LonBox, "Længdegrad", 3, 17);
        var wind = Read(WindBox, "Vind", 1, 40);
        var gust = Read(GustBox, "Vindstød", 1, 60);
        var wave = Read(WaveBox, "Bølger", 0.1, 10);
        var hours = Read(HoursBox, "Sejlvindue", 1, 12);
        var radius = Read(RadiusBox, "Afstand til advarsler", 1, 100);
        if (string.IsNullOrWhiteSpace(NameBox.Text)) errors.Add("Havnen skal have et navn.");

        if (errors.Count > 0)
        {
            ErrorText.Text = string.Join("\n", errors);
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        Result = new Settings
        {
            HarbourName = NameBox.Text.Trim(),
            Latitude = lat,
            Longitude = lon,
            MaxWindMs = wind,
            MaxGustMs = gust,
            MaxWaveM = wave,
            MinWindowHours = (int)Math.Round(hours),
            WarningRadiusKm = radius,
            NotifyWindows = NotifyWindowsBox.IsChecked == true,
            NotifyWarnings = NotifyWarningsBox.IsChecked == true,
            RefreshMinutes = Result.RefreshMinutes,
        }.Normalized();
        StartWithWindows = AutostartBox.IsChecked == true;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
