using System.Drawing;
using System.Drawing.Drawing2D;
using BatteryTray.Core;
using Forms = System.Windows.Forms;
using Media = System.Windows.Media;

namespace BatteryTray.Ui;

/// <summary>
/// The tray icon's right-click menu: devices and their battery on top, then the commands, in the panel's colors.
/// It stays a native ContextMenuStrip, so opening, closing on an outside click and keyboard navigation are Windows
/// Forms' own; only the content and the painting are ours.
/// </summary>
internal sealed class TrayMenu : Forms.ContextMenuStrip
{
    internal sealed record Command(string Text, Media.Geometry Icon, Action Run, bool Highlight = false);

    private const int MaxDevices = 4;
    private readonly Font _text, _strong, _small, _value;

    public TrayMenu()
    {
        _text = new Font("Segoe UI", Px(13), GraphicsUnit.Pixel);
        _strong = new Font("Segoe UI Semibold", Px(13), GraphicsUnit.Pixel);
        _small = new Font("Segoe UI", Px(11), GraphicsUnit.Pixel);
        _value = new Font("Segoe UI Semibold", Px(15), GraphicsUnit.Pixel);
        Font = _text;
        ShowImageMargin = ShowCheckMargin = false;
        Padding = new Forms.Padding(Px(4), Px(6), Px(4), Px(6));
        Renderer = new MenuRenderer(this);
    }

    private int Px(double dip) => (int)Math.Round(dip * DeviceDpi / 96.0);

    /// <summary>
    /// Rebuilds the items. Called on the mouse press, before Windows Forms computes where the menu fits: filling it
    /// while it opens would leave it placed for the old height. An open menu is left alone.
    /// </summary>
    public void Fill(IReadOnlyList<DeviceRowView> devices, Action openDevice, params IReadOnlyList<Command>[] groups)
    {
        if (Visible) return;
        SuspendLayout();
        var old = Items.Cast<Forms.ToolStripItem>().ToArray();
        Items.Clear();
        foreach (var item in old) item.Dispose();

        if (devices.Count == 0)
            Items.Add(new Row { Text = L.T("Nenhum aparelho com bateria", "No device with battery"), Enabled = false });
        foreach (var device in devices.Take(MaxDevices))
        {
            string value = PanelView.ValueText(device);
            var row = new Row
            {
                Device = true, Subtitle = Subtitle(device),
                Fill = device.ValueKind == ValueKind.Percent ? Math.Clamp(device.Percent, 0, 100) / 100f : null,
                FillColor = device.IsStale ? "Level.Stale" : device.IsCharging ? "Charge.Light" : device.IsLow ? "Level.Alert" : "Accent",
                Text = device.Name, Value = value, Glyph = Icons.For(device.CustomIcon ?? device.Kind), Charging = device.IsCharging,
                ValueColor = device.IsStale ? "Text.Tertiary" : device.IsCharging ? "Charge.Light" : device.IsLow ? "Level.Alert" : "Text.Primary",
                AccessibleName = $"{device.Name}, {value}" + (device.IsCharging ? $", {L.T("carregando", "charging")}" : ""),
            };
            row.Click += (_, _) => openDevice();
            Items.Add(row);
        }
        if (devices.Count > MaxDevices)
            Items.Add(new Row { Text = L.T($"+{devices.Count - MaxDevices} outros", $"+{devices.Count - MaxDevices} more"), Enabled = false });

        foreach (var group in groups.Where(g => g.Count > 0))
        {
            Items.Add(new Forms.ToolStripSeparator { AutoSize = false, Height = Px(9) });
            foreach (var command in group)
            {
                var row = new Row { Text = command.Text, Glyph = command.Icon, Highlight = command.Highlight };
                row.Click += (_, _) => command.Run();
                Items.Add(row);
            }
        }

        int width = Px(256);
        foreach (var row in Items.OfType<Row>())
            width = Math.Max(width, Px((row.Device ? DeviceTextLeft : TextLeft) + 14)
                + Math.Max(Measure(row.Text, row.Device || row.Highlight ? _strong : _text), Measure(row.Subtitle, _small))
                + (row.Value is null ? 0 : Px(24) + Measure(row.Value, _value) + (row.Charging ? Px(16) : 0)));
        width = Math.Min(width, Px(360));
        foreach (var row in Items.OfType<Row>()) row.Fixed = new Size(width, Px(row.Device ? 54 : 34));
        MinimumSize = new Size(width, 0); // the menu measures only the text of its items, not the value on the right
        ResumeLayout(true);
    }

    private const int TextLeft = 44, DeviceTextLeft = 54;

    /// <summary>The most useful thing known about the row, in one short line: time left, charging, live, or how old the value is.</summary>
    private static string Subtitle(DeviceRowView device)
    {
        string text = device.IsStale && device.Remaining is { } remaining ? $"{remaining} · {device.Age}" // an old value always shows its age
            : device.Remaining ?? device.ChargeText ?? (device.IsLive ? L.T("ao vivo", "live") : device.Age) ?? "";
        return text.Length == 0 ? "" : char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];
    }

    private static int Measure(string? text, Font font) => Forms.TextRenderer.MeasureText(text, font, Size.Empty, Forms.TextFormatFlags.NoPrefix).Width;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.RoundCorners(Handle);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _text.Dispose();
        _strong.Dispose();
        _small.Dispose();
        _value.Dispose();
    }

    private sealed class Row : Forms.ToolStripMenuItem
    {
        public Size Fixed { get; set; }
        public override Size GetPreferredSize(Size constrainingSize) => Fixed;
        /// <summary>Taller, with the icon on a tile, a second line and a battery bar.</summary>
        public bool Device { get; init; }
        public string Subtitle { get; init; } = "";
        public float? Fill { get; init; }
        public string FillColor { get; init; } = "Accent";
        public string? Value { get; init; }
        public string ValueColor { get; init; } = "Text.Primary";
        public bool Charging { get; init; }
        public bool Highlight { get; init; }
        public Media.Geometry? Glyph { get; init; }
    }

    private sealed class MenuRenderer(TrayMenu menu) : Forms.ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e) => e.Graphics.Clear(Surface);

        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e) { } // drawn by Windows, with the rounded corners

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Rounded(new Rectangle(menu.Px(4), 0, e.Item.Width - menu.Px(8) - 1, e.Item.Height - 1), menu.Px(5));
            using var fill = new SolidBrush(Blend("Level.Track", 0.6f));
            e.Graphics.FillPath(fill, path);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using var line = new SolidBrush(Blend("Level.Track", 0.7f));
            e.Graphics.FillRectangle(line, menu.Px(8), e.Item.Height / 2, e.Item.Width - menu.Px(16), Math.Max(1, menu.Px(1)));
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item is not Row row) return;
            var g = e.Graphics;
            if (row.Device) { PaintDevice(g, row); return; }
            int height = row.Height, right = row.Width - menu.Px(14);
            const Forms.TextFormatFlags flags = Forms.TextFormatFlags.NoPrefix | Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.SingleLine;
            if (row.Value is { } value)
            {
                int width = Measure(value, menu._strong);
                var color = Solid(row.ValueColor);
                Forms.TextRenderer.DrawText(g, value, menu._strong, new Rectangle(right - width, 0, width, height), color, flags | Forms.TextFormatFlags.Right);
                right -= width;
                if (row.Charging)
                {
                    right -= menu.Px(16);
                    Paint(g, Icons.Bolt, right, (height - menu.Px(14)) / 2, menu.Px(14), color);
                }
                right -= menu.Px(10);
            }
            string tone = !row.Enabled ? "Text.Tertiary" : row.Highlight ? "Accent.Text" : "Text.Primary";
            if (row.Glyph is { } glyph)
                Paint(g, glyph, menu.Px(16), (height - menu.Px(16)) / 2, menu.Px(16), Solid(row.Highlight ? tone : "Text.Secondary"));
            int left = menu.Px(row.Glyph is null ? 16 : TextLeft);
            Forms.TextRenderer.DrawText(g, row.Text, row.Highlight ? menu._strong : menu._text,
                new Rectangle(left, 0, right - left, height), Solid(tone), flags | Forms.TextFormatFlags.EndEllipsis);
        }

        private void PaintDevice(Graphics g, Row row)
        {
            const Forms.TextFormatFlags flags = Forms.TextFormatFlags.NoPrefix | Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPadding;
            int right = row.Width - menu.Px(16), left = menu.Px(DeviceTextLeft), tile = menu.Px(32);
            var before = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Rounded(new Rectangle(menu.Px(12), (row.Height - tile) / 2, tile, tile), menu.Px(8)))
            using (var fill = new SolidBrush(Blend("Level.Track", 0.8f)))
                g.FillPath(fill, path);
            if (row.Glyph is { } glyph)
                Paint(g, glyph, menu.Px(12) + (tile - menu.Px(18)) / 2, (row.Height - menu.Px(18)) / 2, menu.Px(18), Solid("Text.Primary"));

            if (row.Fill is { } level)
            {
                int thick = Math.Max(3, menu.Px(3)), y = row.Height - menu.Px(11), full = right - left;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Rounded(new Rectangle(left, y, full, thick), thick / 2))
                using (var fill = new SolidBrush(Solid("Level.Track")))
                    g.FillPath(fill, path);
                int filled = (int)Math.Round(full * level);
                if (filled > thick)
                {
                    using var path = Rounded(new Rectangle(left, y, filled, thick), thick / 2);
                    using var fill = new SolidBrush(Solid(row.FillColor));
                    g.FillPath(fill, path);
                }
            }
            g.SmoothingMode = before;

            int top = menu.Px(7), textHeight = row.Height - menu.Px(row.Fill is null ? 14 : 20);
            if (row.Value is { } value)
            {
                int width = Forms.TextRenderer.MeasureText(value, menu._value, Size.Empty, flags).Width;
                var color = Solid(row.ValueColor);
                Forms.TextRenderer.DrawText(g, value, menu._value, new Rectangle(right - width, top, width, textHeight), color, flags | Forms.TextFormatFlags.Right);
                right -= width;
                if (row.Charging)
                {
                    right -= menu.Px(17);
                    Paint(g, Icons.Bolt, right, top + (textHeight - menu.Px(14)) / 2, menu.Px(14), color);
                }
                right -= menu.Px(10);
            }
            int nameHeight = row.Subtitle.Length == 0 ? textHeight : textHeight * 55 / 100;
            Forms.TextRenderer.DrawText(g, row.Text, menu._strong, new Rectangle(left, top, right - left, nameHeight), Solid("Text.Primary"), flags | Forms.TextFormatFlags.EndEllipsis);
            if (row.Subtitle.Length > 0)
                Forms.TextRenderer.DrawText(g, row.Subtitle, menu._small, new Rectangle(left, top + nameHeight, right - left, textHeight - nameHeight), Solid("Text.Tertiary"),
                    flags | Forms.TextFormatFlags.EndEllipsis);
        }

        private static Color Surface => Raw("Settings.PopupSurface");

        /// <summary>A weaker version of a token, still opaque.</summary>
        private static Color Blend(string key, float strength)
        {
            Color over = Solid(key), under = Surface;
            int Mix(int a, int b) => (int)Math.Round(a * strength + b * (1 - strength));
            return Color.FromArgb(Mix(over.R, under.R), Mix(over.G, under.G), Mix(over.B, under.B));
        }

        private static Color Raw(string key)
        {
            var c = System.Windows.Application.Current.Resources[key] is Media.SolidColorBrush b ? b.Color : Media.Colors.Gray;
            return Color.FromArgb(c.A, c.R, c.G, c.B);
        }

        /// <summary>GDI text ignores alpha: the token is blended with the menu's own background first.</summary>
        private static Color Solid(string key)
        {
            Color over = Raw(key), under = Surface;
            int Mix(int a, int b) => (a * over.A + b * (255 - over.A)) / 255;
            return Color.FromArgb(Mix(over.R, under.R), Mix(over.G, under.G), Mix(over.B, under.B));
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>One of the app's 20x20 icons, as a GDI path.</summary>
        private static void Paint(Graphics g, Media.Geometry icon, int x, int y, int size, Color color)
        {
            float scale = size / 20f;
            var flat = icon.GetFlattenedPathGeometry(0.02, Media.ToleranceType.Absolute);
            using var path = new GraphicsPath(flat.FillRule == Media.FillRule.Nonzero ? FillMode.Winding : FillMode.Alternate);
            foreach (var figure in flat.Figures)
            {
                var points = new List<PointF> { At(figure.StartPoint) };
                foreach (var segment in figure.Segments)
                {
                    if (segment is Media.PolyLineSegment many) points.AddRange(many.Points.Select(At));
                    else if (segment is Media.LineSegment one) points.Add(At(one.Point));
                }
                if (points.Count > 2) path.AddPolygon(points.ToArray());
            }
            var before = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(color);
            g.FillPath(fill, path);
            g.SmoothingMode = before;

            PointF At(System.Windows.Point p) => new(x + (float)p.X * scale, y + (float)p.Y * scale);
        }
    }
}
