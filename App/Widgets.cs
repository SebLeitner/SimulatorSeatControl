using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace SeatControl;

internal static class Ui
{
    internal static readonly Color Canvas = Color.FromArgb(11, 18, 30);
    internal static readonly Color Bar = Color.FromArgb(15, 25, 40);
    internal static readonly Color Card = Color.FromArgb(21, 33, 50);
    internal static readonly Color Hover = Color.FromArgb(28, 44, 64);
    internal static readonly Color Edge = Color.FromArgb(44, 61, 82);
    internal static readonly Color Ink = Color.FromArgb(239, 246, 255);
    internal static readonly Color Muted = Color.FromArgb(159, 178, 200);
    internal static readonly Color Blue = Color.FromArgb(100, 206, 253);
    internal static readonly Color Green = Color.FromArgb(79, 228, 182);
    internal static readonly Color Amber = Color.FromArgb(255, 195, 106);
    internal static readonly Color Red = Color.FromArgb(255, 137, 137);

    public static int Px(this Control control, int units) => (int)Math.Round(units * control.DeviceDpi / 96d);

    public static void Box(Graphics g, Rectangle rect, int radius, Color fill, Color? stroke = null)
    {
        if (rect.Width < 2 || rect.Height < 2) return;
        rect.Width--;
        rect.Height--;
        int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        using var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
        if (stroke.HasValue)
        {
            using var pen = new Pen(stroke.Value);
            g.DrawPath(pen, path);
        }
    }

    public static void Text(Graphics g, string value, Rectangle bounds, int pixels, Color color,
        bool bold = false, bool center = false, bool symbol = false, bool right = false)
    {
        if (bounds.Width < 1 || bounds.Height < 1) return;
        if (symbol && value == Folder)
        {
            float x = bounds.Left + (bounds.Width - pixels) / 2f, y = bounds.Top + (bounds.Height - pixels) / 2f;
            PointF P(float a, float b) => new(x + pixels * a / 20, y + pixels * b / 20);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var outline = new Pen(color, pixels * 0.085f) { LineJoin = LineJoin.Round };
            g.DrawPolygon(outline, new PointF[] { P(1, 3), P(8, 3), P(10.5f, 6), P(19, 6), P(19, 17), P(1, 17) });
            g.DrawLine(outline, P(1, 8.5f), P(19, 8.5f));
            return;
        }
        string family = symbol ? "Segoe MDL2 Assets" : bold ? "Segoe UI Semibold" : "Segoe UI";
        using var font = new Font(family, pixels, GraphicsUnit.Pixel);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        if (center) flags |= TextFormatFlags.HorizontalCenter;
        if (right) flags |= TextFormatFlags.Right;
        TextRenderer.DrawText(g, value, font, bounds, color, flags);
    }

    public const string Folder = "folder";

    public static Color Status(Phase phase) => phase switch
    {
        Phase.Running => Green,
        Phase.Broken => Red,
        Phase.Unknown => Amber,
        Phase.Starting => Blue,
        _ => Muted
    };
}

internal enum ButtonStyle { Normal, Primary, Focus, Flat, Selected }

internal sealed class ActionButton : Button
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ButtonStyle Kind { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Glyph { get; set; }
    private bool hot;

    public ActionButton(string caption, string glyph = "", ButtonStyle kind = ButtonStyle.Normal)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Text = caption;
        Glyph = glyph;
        Kind = kind;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        int D(int n) => this.Px(n);
        var g = e.Graphics;
        g.Clear(BackColor);
        var (bg, fg, edge) = Kind switch
        {
            ButtonStyle.Primary => (hot ? Color.FromArgb(151, 226, 255) : Ui.Blue, Ui.Canvas, Ui.Blue),
            ButtonStyle.Focus => (hot ? Color.FromArgb(32, 89, 84) : Color.FromArgb(23, 63, 65),
                Ui.Green, Color.FromArgb(34, 107, 95)),
            ButtonStyle.Selected => (Color.FromArgb(22, 57, 78), Ui.Blue, Color.FromArgb(40, 100, 130)),
            ButtonStyle.Flat => (hot ? Ui.Hover : BackColor, hot ? Ui.Ink : Ui.Muted, Color.Transparent),
            _ => (hot ? Ui.Hover : Ui.Card, Ui.Ink, Ui.Edge)
        };
        if (!Enabled) (bg, fg, edge) = (Ui.Bar, Ui.Muted, Ui.Edge);
        Ui.Box(g, ClientRectangle, D(9), bg, Focused && ShowFocusCues ? Ui.Ink : edge);
        bool hasText = Text.Length != 0;
        int offset = Glyph.Length == 0 ? 0 : D(22);
        if (Glyph.Length != 0)
        {
            int left = hasText ? D(13) : 0;
            Ui.Text(g, Glyph, new Rectangle(left, 0, hasText ? D(20) : Width, Height),
                D(hasText ? 15 : 17), fg, center: true, symbol: true);
        }
        if (hasText)
            Ui.Text(g, Text, new Rectangle(offset, 0, Width - offset, Height), D(14), fg, true, true);
    }
}

internal sealed class ToolCard : Control
{
    private readonly ActionButton action = new("");
    private readonly ActionButton options = new("", "\uE712", ButtonStyle.Flat);
    private readonly ToolTip tips = new() { InitialDelay = 350, ReshowDelay = 100, AutoPopDelay = 9000 };
    private readonly Icon? icon;
    public Entry Entry { get; private set; }

    public ToolCard(Entry entry, Action<Entry> activate, Action<Tool, Control> menu)
    {
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Ui.Card;
        Entry = entry;
        var tool = entry.Tool;
        var source = tool.Watch ?? (tool.IsUrl ? null : tool.Target);
        try
        {
            if (source != null && !source.StartsWith(@"\\") && File.Exists(source))
                icon = Icon.ExtractIcon(source, 0, this.Px(32)) ?? Icon.ExtractAssociatedIcon(source);
        }
        catch (Exception) { /* Initials are the fallback for inaccessible application icons. */ }

        options.AccessibleName = $"Menü für {tool.Name}";
        tips.SetToolTip(options, "Prozess zuordnen oder Verknüpfung anzeigen");
        options.Click += (_, _) => menu(tool, options);
        action.Click += (_, _) => activate(Entry);
        Click += (_, _) => { if (Entry.State.CanFocus) activate(Entry); };
        Controls.AddRange([action, options]);
        UpdateEntry(entry);
    }

    public void UpdateEntry(Entry entry)
    {
        Entry = entry;
        var (tool, state) = entry;
        AccessibleName = $"{tool.Name} · {state.Label}";
        Cursor = state.CanFocus ? Cursors.Hand : Cursors.Default;
        action.Kind = state.Phase == Phase.Running ? ButtonStyle.Focus : ButtonStyle.Primary;
        action.Glyph = state.Phase == Phase.Running ? "\uE740" : "\uE768";
        action.Text = state.Action;
        action.Enabled = state.CanStart || state.CanFocus;
        action.AccessibleName = $"{tool.Name} · {state.Action}";
        string hint = $"{tool.Name}\n{tool.Target ?? tool.Link}";
        if (tool.HasOverride) hint += $"\nProzess: {tool.Watch}";
        tips.SetToolTip(this, hint + "\n" + state.Hint);
        tips.SetToolTip(action, state.Hint);
        Invalidate(true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int D(int n) => this.Px(n);
        options.SetBounds(Width - D(47), D(15), D(32), D(32));
        action.SetBounds(Width - D(132), Height - D(54), D(114), D(38));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int D(int n) => this.Px(n);
        var (tool, state) = Entry;
        g.Clear(Ui.Canvas);
        Ui.Box(g, ClientRectangle, D(15), Ui.Card,
            state.Phase == Phase.Running ? Color.FromArgb(38, 86, 87) : Ui.Edge);
        var tile = new Rectangle(D(18), D(19), D(48), D(48));
        var tint = icon != null || tool.IsUrl || tool.Name.Length == 0 ? Ui.Blue : (tool.Name[0] % 5) switch
        {
            0 => Color.FromArgb(188, 165, 255),
            1 => Ui.Green,
            2 => Ui.Amber,
            3 => Color.FromArgb(255, 162, 191),
            _ => Ui.Blue
        };
        Ui.Box(g, tile, D(12), icon != null ? Ui.Hover : Color.FromArgb(28, tint));
        if (icon != null) g.DrawIcon(icon, Rectangle.Inflate(tile, -D(8), -D(8)));
        else if (tool.IsUrl)
            Ui.Text(g, "\uE774", tile, D(23), Ui.Blue, center: true, symbol: true);
        else
            Ui.Text(g, tool.Name[..Math.Min(2, tool.Name.Length)].ToUpperInvariant(), tile,
                D(17), tint, true, true);

        Ui.Text(g, tool.Name, new Rectangle(D(80), D(17), Width - D(129), D(27)), D(17), Ui.Ink, true);
        Ui.Text(g, tool.Caption, new Rectangle(D(80), D(44), Width - D(102), D(22)), D(13), Ui.Muted);
        using var line = new Pen(Ui.Edge);
        g.DrawLine(line, D(18), D(84), Width - D(18), D(84));
        var color = Ui.Status(state.Phase);
        using var dot = new SolidBrush(color);
        g.FillEllipse(dot, D(20), Height - D(39), D(8), D(8));
        Ui.Text(g, state.Label, new Rectangle(D(36), Height - D(54), Width - D(172), D(38)),
            D(13), color, true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { tips.Dispose(); icon?.Dispose(); }
        base.Dispose(disposing);
    }
}
