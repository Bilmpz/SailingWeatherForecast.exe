using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using Sejlvejr.Core;
using Forms = System.Windows.Forms;

namespace Sejlvejr;

/// <summary>Draws the tray icon: a rounded square in the status colour with the wind in whole m/s.</summary>
internal static class TrayIconRenderer
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr handle);

    public static Color ColorFor(WindStatus status) => status switch
    {
        WindStatus.Ok => Color.FromArgb(0x0F, 0x7B, 0x0F),
        WindStatus.Near => Color.FromArgb(0xCA, 0x7A, 0x00),
        WindStatus.Over => Color.FromArgb(0xC4, 0x2B, 0x1C),
        _ => Color.FromArgb(0x6E, 0x6E, 0x6E),
    };

    /// <summary>The caller owns <paramref name="handle"/> and must pass it to <see cref="DestroyIcon"/> when the icon is replaced.</summary>
    public static Icon Render(WindStatus status, double? windMs, out IntPtr handle)
    {
        var size = Math.Max(16, Forms.SystemInformation.SmallIconSize.Width);
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.Clear(Color.Transparent);

            using (var path = RoundedSquare(size, size * 0.22f))
            using (var fill = new SolidBrush(ColorFor(status)))
            {
                graphics.FillPath(fill, path);
            }

            var text = windMs is double wind
                ? Math.Min(99, Math.Round(wind, MidpointRounding.AwayFromZero)).ToString("0", CultureInfo.InvariantCulture)
                : "–";
            var fontPx = text.Length >= 2 ? size * 0.64f : size * 0.74f;
            using var font = new Font("Segoe UI", fontPx, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString(text, font, Brushes.White, new RectangleF(-1, size * 0.04f, size + 2, size), format);
        }
        handle = bitmap.GetHicon();
        return Icon.FromHandle(handle);
    }

    private static GraphicsPath RoundedSquare(int size, float radius)
    {
        var diameter = radius * 2;
        var edge = size - 1f;
        var path = new GraphicsPath();
        path.AddArc(0, 0, diameter, diameter, 180, 90);
        path.AddArc(edge - diameter, 0, diameter, diameter, 270, 90);
        path.AddArc(edge - diameter, edge - diameter, diameter, diameter, 0, 90);
        path.AddArc(0, edge - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
