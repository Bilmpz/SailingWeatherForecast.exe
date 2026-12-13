using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Sejlvejr.Core;

namespace Sejlvejr;

/// <summary>Follows Windows' light or dark app mode, with colours close to Windows 11's own.</summary>
internal static class Theme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const int DwmUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static bool IsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    public static void Apply(ResourceDictionary resources, bool dark)
    {
        resources["Surface"] = Brush(dark ? "#FF202020" : "#FFF3F3F3");
        resources["Card"] = Brush(dark ? "#FF2B2B2B" : "#FFFFFFFF");
        resources["Stroke"] = Brush(dark ? "#1FFFFFFF" : "#14000000");
        resources["Hover"] = Brush(dark ? "#0FFFFFFF" : "#0A000000");
        resources["TextPrimary"] = Brush(dark ? "#FFFFFFFF" : "#E4000000");
        resources["TextSecondary"] = Brush(dark ? "#C5FFFFFF" : "#9E000000");
        resources["Accent"] = Brush(dark ? "#FF60CDFF" : "#FF005FB8");
        resources["OnAccent"] = Brush(dark ? "#FF000000" : "#FFFFFFFF");
    }

    public static Color StatusColor(WindStatus status, bool dark) => status switch
    {
        WindStatus.Ok => (Color)ColorConverter.ConvertFromString(dark ? "#FF6CCB5F" : "#FF0F7B0F"),
        WindStatus.Near => (Color)ColorConverter.ConvertFromString(dark ? "#FFFCE100" : "#FF9D5D00"),
        WindStatus.Over => (Color)ColorConverter.ConvertFromString(dark ? "#FFFF99A4" : "#FFC42B1C"),
        _ => (Color)ColorConverter.ConvertFromString("#FF8A8A8A"),
    };

    /// <summary>Sets the status colour and its faint background on a window's own resources.</summary>
    public static void ApplyStatus(ResourceDictionary resources, WindStatus status, bool dark)
    {
        var color = StatusColor(status, dark);
        var status1 = new SolidColorBrush(color);
        status1.Freeze();
        var back = new SolidColorBrush(Color.FromArgb(0x1F, color.R, color.G, color.B));
        back.Freeze();
        resources["StatusBrush"] = status1;
        resources["StatusBack"] = back;
    }

    /// <summary>Gives a normal window a dark title bar when Windows is in dark mode.</summary>
    public static void ApplyTitleBar(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var useDark = IsDark() ? 1 : 0;
            try
            {
                DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DwmUseImmersiveDarkMode, ref useDark, sizeof(int));
            }
            catch (Exception)
            {
                // older Windows: keep the default title bar
            }
        };
    }
}
