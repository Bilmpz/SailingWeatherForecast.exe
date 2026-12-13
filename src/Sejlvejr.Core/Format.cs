using System.Globalization;

namespace Sejlvejr.Core;

/// <summary>Numbers, times and spans written the Danish way.</summary>
public static class Format
{
    public static readonly CultureInfo Danish = CultureInfo.GetCultureInfo("da-DK");
    private static readonly string[] Weekdays = { "søn", "man", "tir", "ons", "tor", "fre", "lør" };

    public static string Num(double value, int decimals = 0)
    {
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0) rounded = 0; // no "-0"
        return rounded.ToString(decimals == 0 ? "0" : "0." + new string('0', decimals), Danish);
    }

    /// <summary>"+12", "−8" (with a real minus sign) or "0".</summary>
    public static string Signed(double value)
    {
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded > 0 ? $"+{Num(rounded)}" : rounded < 0 ? $"−{Num(-rounded)}" : "0";
    }

    public static string Clock(DateTimeOffset time, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(time, zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"i dag", "i morgen" or e.g. "tir 15/12".</summary>
    public static string Day(DateTimeOffset time, DateTimeOffset now, TimeZoneInfo zone)
    {
        var date = TimeZoneInfo.ConvertTime(time, zone).Date;
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var days = (date - today).Days;
        if (days == 0) return "i dag";
        if (days == 1) return "i morgen";
        return $"{Weekdays[(int)date.DayOfWeek]} {date.Day}/{date.Month}";
    }

    /// <summary>"i morgen 09:00–15:00", or with both days when the span crosses midnight.</summary>
    public static string Span(DateTimeOffset from, DateTimeOffset to, DateTimeOffset now, TimeZoneInfo zone)
    {
        var fromDay = Day(from, now, zone);
        var toDay = Day(to, now, zone);
        return fromDay == toDay
            ? $"{fromDay} {Clock(from, zone)}–{Clock(to, zone)}"
            : $"{fromDay} {Clock(from, zone)} – {toDay} {Clock(to, zone)}";
    }

    public static string Coordinate(double value) => value.ToString("0.0000", CultureInfo.InvariantCulture);

    public static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
}
