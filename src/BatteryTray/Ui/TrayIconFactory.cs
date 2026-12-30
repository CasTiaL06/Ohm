using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using BatteryTray.Core;

namespace BatteryTray.Ui;

public static class TrayIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    public static int SmallIconSize => Math.Max(16, System.Windows.Forms.SystemInformation.SmallIconSize.Width);

    internal const int ChargingFrames = 36;
    private static readonly int[] ChargingStops = [0xEF4444, 0xEAB308, 0x22C55E];

    internal static int ChargingColor(int frame)
    {
        const int framesPerStop = ChargingFrames / 3;
        int segment = frame / framesPerStop;
        int from = ChargingStops[segment], to = ChargingStops[(segment + 1) % ChargingStops.Length];
        double amount = (double)(frame % framesPerStop) / framesPerStop;
        int Channel(int shift)
        {
            int a = (from >> shift) & 255, b = (to >> shift) & 255;
            return (int)Math.Round(a + (b - a) * amount);
        }
        return (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }

    /// <summary>Drawn instead of a fill level: the bolt, only while something is charging.</summary>
    public const int Charging = -1;

    /// <summary>What the battery shows inside: the bolt, a fill in steps of 10 (never empty while there is a value), or nothing without a value.</summary>
    public static int? Level(int? percent, bool charging) =>
        charging ? Charging : percent is int value ? Math.Clamp((value + 5) / 10 * 10, 10, 100) : null;

    public static Icon Create(int rgb, int size, int? percent = null, int? level = null)
    {
        var color = Color.FromArgb(unchecked((int)0xFF000000) | rgb);
        using var bitmap = percent is int value ? DrawPercentage(size, color, value) : DrawMark(size, color, level);
        return ToIcon(bitmap);
    }

    private static Icon ToIcon(Bitmap bitmap)
    {
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally { DestroyIcon(handle); }
    }

    private static Bitmap DrawPercentage(int size, Color color, int percent)
    {
        var bitmap = new Bitmap(size, size);
        using var graphics = Graphics.FromImage(bitmap);
        using var font = new Font("Segoe UI", size * (percent == 100 ? 0.51f : 0.72f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(color);
        using var alignment = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        graphics.DrawString(percent.ToString(System.Globalization.CultureInfo.InvariantCulture), font, ink,
            new RectangleF(0, 0, size, size), alignment);
        return bitmap;
    }

    public static Bitmap DrawMark(int size, Color color, int? level)
    {
        var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            graphics.ScaleTransform(size / 32f, size / 32f);

            using var outline = new Pen(color, 3.5f);
            using var ink = new SolidBrush(color);
            using var body = new GraphicsPath();
            body.AddArc(2.5f, 7.5f, 10, 10, 180, 90);
            body.AddArc(17, 7.5f, 10, 10, 270, 90);
            body.AddArc(17, 14.5f, 10, 10, 0, 90);
            body.AddArc(2.5f, 14.5f, 10, 10, 90, 90);
            body.CloseFigure();
            graphics.DrawPath(outline, body);
            graphics.FillRectangle(ink, 27, 12, 4, 8);
            if (level is > 0) graphics.FillRectangle(ink, 6, 11, Math.Max(4f, 17.5f * level.Value / 100), 10);
            if (level == Charging) graphics.FillPolygon(ink, new PointF[] { new(21, 1), new(9, 17.5f), new(15, 17.5f),
                new(9, 31), new(22, 14), new(16, 14) });
        }
        return bitmap;
    }

}
