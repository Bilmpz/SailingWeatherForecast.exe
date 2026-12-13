using System;
using Microsoft.Win32;

namespace Sejlvejr;

/// <summary>Start with Windows via the current user's Run key. No admin rights needed.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Sejlvejr";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled && Environment.ProcessPath is string path) key.SetValue(ValueName, $"\"{path}\"");
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception)
        {
            // a locked-down machine may refuse; the app works without it
        }
    }
}
