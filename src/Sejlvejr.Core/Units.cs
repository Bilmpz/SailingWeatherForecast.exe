namespace Sejlvejr.Core;

public static class Units
{
    public const double KnotsPerMs = 1.943844;

    /// <summary>Upper wind-speed limit (m/s) of Beaufort force 0-11; anything above the last is force 12.</summary>
    private static readonly double[] BeaufortLimits = { 0.3, 1.6, 3.4, 5.5, 8.0, 10.8, 13.9, 17.2, 20.8, 24.5, 28.5, 32.7 };

    private static readonly string[] BeaufortNames =
    {
        "stille", "næsten stille", "svag vind", "let vind", "jævn vind", "frisk vind", "hård vind",
        "stiv kuling", "hård kuling", "stormende kuling", "storm", "stærk storm", "orkan",
    };

    private static readonly string[] CompassPoints =
    {
        "N", "NNØ", "NØ", "ØNØ", "Ø", "ØSØ", "SØ", "SSØ", "S", "SSV", "SV", "VSV", "V", "VNV", "NV", "NNV",
    };

    public static double ToKnots(double ms) => ms * KnotsPerMs;

    public static int Beaufort(double ms)
    {
        for (var force = 0; force < BeaufortLimits.Length; force++)
        {
            if (ms < BeaufortLimits[force]) return force;
        }
        return 12;
    }

    public static string BeaufortName(double ms) => BeaufortNames[Beaufort(ms)];

    /// <summary>Danish 16-point compass name for a bearing in degrees.</summary>
    public static string Compass(double degrees)
    {
        var normalised = ((degrees % 360) + 360) % 360;
        var index = (int)Math.Round(normalised / 22.5, MidpointRounding.AwayFromZero) % 16;
        return CompassPoints[index];
    }

    /// <summary>The value if it is a finite number inside the range, otherwise null. Guards against fill values over land.</summary>
    public static double? InRange(double? value, double min, double max) =>
        value is double x && double.IsFinite(x) && x >= min && x <= max ? x : null;

    /// <summary>DMI's models report air temperature in kelvin; a value that already looks like °C is kept.</summary>
    public static double? KelvinToCelsius(double? value)
    {
        var kelvin = InRange(value, 180, 340);
        return kelvin is double k ? k - 273.15 : InRange(value, -60, 60);
    }
}
