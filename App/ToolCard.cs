namespace SeatControl;

internal sealed class ToolCard : Button
{
    private readonly ToolTip tips = new() { InitialDelay = 350, ReshowDelay = 100, AutoPopDelay = 9000 };
    private readonly Icon? icon;
    private readonly Action<Tool, Control> showMenu;
    private readonly Action<ToolCard> drag;
    private bool hot, symbols, target, suppressClick;
    private int zoom = 100;
    private Point? pressed;

    private Bitmap? customImage;
    internal string Title { get; private set; } = "";

    internal static Bitmap LoadImage(string path)
    {
        if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            using var ico = new Icon(path, 64, 64);
            return ico.ToBitmap();
        }
        using var img = Image.FromFile(path);
        return new Bitmap(img, 80, 80);
    }

    internal void Customize(string? title, string? image)
    {
        Title = string.IsNullOrWhiteSpace(title) ? Entry.Tool.Name : title;
        customImage?.Dispose();
        customImage = null;
        try { if (image != null) customImage = LoadImage(image); }
        catch (Exception) { /* Use the default icon when the custom file was moved. */ }
        UpdateEntry(Entry);
    }

    public Entry Entry { get; private set; }
    internal bool CanActivate => Entry.State.CanStart || Entry.State.CanFocus;

    public ToolCard(Entry entry, Action<Entry> activate, Action<Tool, Control> menu, Action<ToolCard> drag)
    {
        showMenu = menu;
        this.drag = drag;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Ui.Canvas;
        Entry = entry;
        var tool = entry.Tool;
        Title = tool.Name;
        var source = tool.ByName || tool.Kind != Shelf.Programs ? null : tool.Watch ?? (tool.IsUrl ? null : tool.Target);
        try
        {
            if (source != null && !source.StartsWith(@"\\") && File.Exists(source))
                icon = Icon.ExtractIcon(source, 0, this.Px(64)) ?? Icon.ExtractAssociatedIcon(source);
        }
        catch (Exception) { /* Fall back to the initials. */ }

        Click += (_, _) => { if (CanActivate) activate(Entry); };
        UpdateEntry(entry);
    }

    public void UpdateEntry(Entry entry)
    {
        Entry = entry;
        var (tool, state) = entry;
        Text = state.Phase switch
        {
            Phase.Running when !state.CanFocus => "Aktiv",
            Phase.Starting => "Startet …",
            Phase.Broken => "Prüfen",
            _ => state.Action
        };
        if (tool.Kind != Shelf.Programs && state.CanStart) Text = "Öffnen";
        AccessibleName = $"{Title} · {state.Label} · {Text}";
        Cursor = CanActivate ? Cursors.Hand : Cursors.Default;
        string info = $"{Title}\n{Path.GetFileName(tool.Link)}\n{tool.Target ?? tool.Link}";
        if (tool.HasOverride) info += $"\nProzess: {tool.Watch}";
        tips.SetToolTip(this, $"{info}\n{state.Label} · {state.Hint}\nRechtsklick für Optionen");
        Invalidate();
    }

    internal void SetAppearance(bool compactSymbols, int percent)
    {
        if (symbols == compactSymbols && zoom == percent) return;
        symbols = compactSymbols;
        zoom = percent;
        Invalidate();
    }

    internal void MarkDrop(bool value) { target = value; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        suppressClick = false;
        pressed = e.Button == MouseButtons.Left ? e.Location : null;
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pressed is not Point p || e.Button != MouseButtons.Left) return;
        var size = SystemInformation.DragSize;
        if (Math.Abs(p.X - e.X) * 2 < size.Width && Math.Abs(p.Y - e.Y) * 2 < size.Height) return;
        pressed = null;
        suppressClick = true;
        Capture = false;
        try { drag(this); }
        finally { suppressClick = false; Invalidate(); }
    }

    protected override void OnClick(EventArgs e)
    {
        if (suppressClick) return;
        if (pressed is Point p && MenuRect.Contains(p)) showMenu(Entry.Tool, this);
        else base.OnClick(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        pressed = null;
        if (e.Button == MouseButtons.Right) showMenu(Entry.Tool, this);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyData == Keys.Apps || e.KeyData == (Keys.Shift | Keys.F10))
        {
            showMenu(Entry.Tool, this);
            e.SuppressKeyPress = true;
        }
        else base.OnKeyDown(e);
    }

    private Rectangle MenuRect => new(Width - this.Px(29), 0, this.Px(29), this.Px(26));
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int D(int n) => this.Px(n);
        int Z(int n) => (int)Math.Round(D(n) * zoom / 100d);
        var (tool, state) = Entry;
        g.Clear(Ui.Canvas);
        bool active = hot || Focused && ShowFocusCues;
        Color surface = target ? Color.FromArgb(25, 68, 87) : active ? Ui.Hover : symbols ? Ui.Canvas : Ui.Card;
        Ui.Box(g, ClientRectangle, D(12), surface, target || active ? Ui.Blue : symbols ? Ui.Canvas : Ui.Edge);
        if (hot || Focused)
            Ui.Text(g, "\uE712", MenuRect, D(15), Ui.Muted, center: true, symbol: true);

        int side = Z(symbols ? 35 : 40);
        var tile = new Rectangle((Width - side) / 2, Z(symbols ? 7 : 12), side, side);
        if (customImage != null) g.DrawImage(customImage, tile);
        else if (tool.Kind == Shelf.Folders) Ui.Text(g, Ui.Folder, tile, Z(30), Ui.Amber, center: true, symbol: true);
        else if (icon != null) g.DrawIcon(icon, tile);
        else
        {
            Color tint = (tool.Name.FirstOrDefault() % 5) switch
            {
                0 => Color.FromArgb(188, 165, 255), 1 => Ui.Green, 2 => Ui.Amber,
                3 => Color.FromArgb(255, 162, 191), _ => Ui.Blue
            };
            Ui.Box(g, tile, Z(10), Color.FromArgb(34, tint));
            var words = tool.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string letters = words.Length > 1 ? $"{words[0][0]}{words[1][0]}" : tool.Name[..Math.Min(2, tool.Name.Length)];
            Ui.Text(g, tool.IsUrl ? "\uE774" : letters.ToUpperInvariant(), tile,
                Z(tool.IsUrl ? 22 : 16), tint, true, true, tool.IsUrl);
        }

        int font = Math.Clamp(Z(symbols ? 13 : 15), D(12), D(19));
        Ui.Text(g, Title, new Rectangle(D(5), tile.Bottom + Z(4), Width - D(10), Math.Max(Z(22), D(17))),
            font, Ui.Ink, true, true);
        string glyph = state.Phase switch
        {
            Phase.Ready when tool.Kind != Shelf.Programs => "\uE8A7",
            Phase.Ready => "\uE768", Phase.Running when state.CanFocus => "\uE740",
            Phase.Running => "●", Phase.Starting => "\uE823", _ => "\uE7BA"
        };
        Color color = state.Phase == Phase.Ready ? Ui.Blue : Ui.Status(state.Phase);
        if (symbols)
        {
            int size = Math.Max(D(18), Z(22));
            var badge = new Rectangle(tile.Right - size / 2, tile.Bottom - size + Z(3), size, size);
            Ui.Box(g, badge, size / 2, surface, Ui.Edge);
            Ui.Text(g, glyph, badge, Math.Max(D(11), Z(12)), color, center: true, symbol: glyph != "●");
        }
        else
        {
            int line = Math.Max(D(16), Z(21)), top = Height - line - Z(8);
            int textSize = Math.Clamp(Z(13), D(11), D(17));
            using var face = new Font("Segoe UI Semibold", textSize, GraphicsUnit.Pixel);
            int length = TextRenderer.MeasureText(g, Text, face, Size.Empty, TextFormatFlags.NoPadding).Width + D(3);
            int x = (Width - length - textSize - D(6)) / 2;
            Ui.Text(g, glyph, new Rectangle(x, top, textSize + D(2), line), textSize, color, center: true, symbol: glyph != "●");
            Ui.Text(g, Text, new Rectangle(x + textSize + D(6), top, length, line), textSize, color, true);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { tips.Dispose(); icon?.Dispose(); customImage?.Dispose(); }
        base.Dispose(disposing);
    }
}
