using System.Diagnostics;

namespace SeatControl;

internal sealed class MainWindow : Form
{
    private readonly string folder;
    private readonly MonitorLoop watcher;
    private readonly PendingStarts pending = new();
    private readonly List<ToolCard> cards = [];
    private readonly ActionButton open = new("Tools-Ordner", Ui.Folder);
    private readonly ActionButton reload = new("", "\uE72C");
    private readonly ActionButton[] tabs = [new("Alle"), new("Läuft"), new("Bereit"), new("Prüfen")];
    private readonly TextBox search = new()
    {
        PlaceholderText = "Tools suchen", BorderStyle = BorderStyle.None, BackColor = Ui.Card,
        ForeColor = Ui.Ink, AccessibleName = "Tools suchen", Font = new Font("Segoe UI", 10)
    };
    private readonly ActionButton clear = new("", "\uE711", ButtonStyle.Flat);
    private readonly Panel grid = new() { AutoScroll = true, BackColor = Ui.Canvas };
    private readonly ActionButton emptyAction = new("", kind: ButtonStyle.Primary);
    private readonly ToolTip tips = new();
    private readonly ContextMenuStrip menu = new();
    private Rectangle searchBounds;
    private int filter;
    private bool loading = true, layoutBusy;
    private string? problem;
    private DateTime updated;
    private string? notice;
    private long noticeUntil;

    public MainWindow(string folder, bool monitor = true)
    {
        this.folder = folder;
        watcher = new MonitorLoop(folder, (entries, error) =>
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke(() => Render(entries, error)); }
            catch (InvalidOperationException) { /* Closing */ }
        });
        Text = "SimulatorSeatControl";
        Icon = Icon.ExtractIcon(Environment.ProcessPath!, 0, D(48));
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Ui.Canvas;
        ForeColor = Ui.Ink;
        DoubleBuffered = true;
        KeyPreview = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        MinimumSize = new Size(D(712), D(480));
        ClientSize = new Size(D(1080), D(720));

        open.BackColor = reload.BackColor = Ui.Bar;
        open.Click += (_, _) => OpenFolder();
        reload.AccessibleName = "Aktualisieren";
        reload.Click += (_, _) => RefreshTools();
        tips.SetToolTip(open, folder);
        tips.SetToolTip(reload, "Jetzt aktualisieren (F5)");
        clear.AccessibleName = "Suche leeren";
        clear.BackColor = Ui.Card;
        clear.Click += (_, _) => { search.Clear(); search.Focus(); };
        search.TextChanged += (_, _) => Arrange(true);
        search.GotFocus += (_, _) => Invalidate(searchBounds);
        search.LostFocus += (_, _) => Invalidate(searchBounds);
        Controls.AddRange([open, reload]);
        for (int i = 0; i < tabs.Length; i++)
        {
            int index = i;
            tabs[i].Click += (_, _) => { filter = index; Arrange(true); };
            Controls.Add(tabs[i]);
        }
        Controls.AddRange([search, clear, grid]);
        grid.Controls.Add(emptyAction);
        grid.Paint += PaintEmpty;
        emptyAction.Click += (_, _) =>
        {
            if (problem != null) RefreshTools();
            else if (cards.Count == 0) OpenFolder();
            else { filter = 0; search.Clear(); Arrange(true); }
        };
        AllowDrop = true;
        DragEnter += (_, e) =>
        {
            if (DroppedLinks(e).Length > 0) e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) => Import(DroppedLinks(e));
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => BeginInvoke(() => Arrange());
        Shown += (_, _) => { Arrange(); if (monitor) watcher.Start(); };
        FormClosed += (_, _) => watcher.Signal(quit: true);
        Arrange();
    }

    private int D(int n) => this.Px(n);

    internal void Render(Entry[] entries, string? error = null)
    {
        if (IsDisposed) return;
        loading = false;
        updated = DateTime.Now;
        problem = error;
        long now = Environment.TickCount64;
        if (now >= noticeUntil) notice = null;
        bool rebuild = !cards.Select(c => c.Entry.Tool).SequenceEqual(entries.Select(e => e.Tool));
        bool changed = rebuild;
        grid.SuspendLayout();
        if (rebuild)
        {
            foreach (var card in cards) card.Dispose();
            cards.Clear();
            if (entries.Length == 0) { filter = 0; search.Clear(); }
        }
        for (int i = 0; i < entries.Length; i++)
        {
            var item = entries[i];
            var merged = item with { State = pending.Merge(item.Tool, item.State, now) };
            if (rebuild)
            {
                var card = new ToolCard(merged, ActivateTool, ShowMenu);
                grid.Controls.Add(card);
                cards.Add(card);
            }
            else if (cards[i].Entry != merged)
            {
                changed = true;
                cards[i].UpdateEntry(merged);
            }
        }
        grid.ResumeLayout();
        if (changed || cards.Count == 0) Arrange(rebuild);
        Invalidate();
    }

    private static int Group(State state) => state.Phase switch
    {
        Phase.Running => 1,
        Phase.Ready or Phase.Starting => 2,
        _ => 3
    };

    private bool Matches(ToolCard card)
    {
        var (tool, state) = card.Entry;
        if (filter != 0 && filter != Group(state)) return false;
        string term = search.Text.Trim();
        return tool.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || tool.Caption.Contains(term, StringComparison.CurrentCultureIgnoreCase);
    }

    private void Arrange(bool resetScroll = false)
    {
        if (layoutBusy || IsDisposed) return;
        layoutBusy = true;
        try
        {
            int w = ClientSize.Width, margin = D(28), gap = D(16);
            reload.SetBounds(w - margin - D(42), D(23), D(42), D(42));
            open.SetBounds(reload.Left - D(158), D(23), D(148), D(42));
            bool populated = cards.Count > 0;
            string[] names = ["Alle", "Läuft", "Bereit", "Prüfen"];
            int x = margin;
            for (int i = 0; i < tabs.Length; i++)
            {
                var tab = tabs[i];
                int count = i == 0 ? cards.Count : cards.Count(c => Group(c.Entry.State) == i);
                tab.Text = $"{names[i]}  {count}";
                tab.Kind = i == filter ? ButtonStyle.Selected : ButtonStyle.Flat;
                tab.Visible = populated;
                tab.SetBounds(x, D(108), D(i == 0 ? 80 : 92), D(38));
                tab.Invalidate();
                x = tab.Right + D(4);
            }
            int sw = Math.Min(D(258), Math.Max(D(154), w - margin - x - gap));
            searchBounds = new Rectangle(w - margin - sw, D(107), sw, D(40));
            search.Visible = populated;
            clear.Visible = populated && search.Text.Length != 0;
            search.SetBounds(searchBounds.Left + D(39), searchBounds.Top + (D(40) - search.PreferredHeight) / 2,
                sw - D(78), search.PreferredHeight);
            clear.SetBounds(searchBounds.Right - D(36), D(111), D(30), D(31));

            int top = D(populated ? 166 : 112);
            grid.SetBounds(margin, top, Math.Max(1, w - 2 * margin), Math.Max(1, ClientSize.Height - top - D(48)));
            if (resetScroll) grid.AutoScrollPosition = Point.Empty;
            var shown = cards.Where(Matches).ToList();
            int h = D(154);
            int cols = Math.Max(1, (grid.Width + gap) / (D(307) + gap));
            int HeightFor(int columns) => Math.Max(0, ((shown.Count + columns - 1) / columns) * (h + gap) - gap);
            bool scroll = HeightFor(cols) > grid.Height;
            int usable = grid.Width - (scroll ? SystemInformation.VerticalScrollBarWidth + D(5) : 0);
            cols = Math.Max(1, (usable + gap) / (D(307) + gap));
            int width = (usable - (cols - 1) * gap) / cols;
            grid.SuspendLayout();
            grid.AutoScrollMinSize = new Size(0, HeightFor(cols));
            int y = grid.AutoScrollPosition.Y;
            foreach (var card in cards) card.Visible = Matches(card);
            for (int i = 0; i < shown.Count; i++)
                shown[i].SetBounds(i % cols * (width + gap), y + i / cols * (h + gap), width, h);

            emptyAction.Visible = shown.Count == 0 && !loading;
            emptyAction.Text = problem != null ? "Erneut versuchen" : populated ? "Alle anzeigen" : "Ordner öffnen";
            emptyAction.SetBounds((grid.Width - D(168)) / 2, grid.Height / 2 + D(56), D(168), D(40));
            grid.ResumeLayout();
            grid.Invalidate();
            Invalidate();
        }
        finally { layoutBusy = false; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        using var band = new SolidBrush(Ui.Bar);
        g.FillRectangle(band, 0, 0, w, D(88));
        using var edge = new Pen(Ui.Edge);
        g.DrawLine(edge, 0, D(87), w, D(87));
        if (Icon != null) g.DrawIcon(Icon, new Rectangle(D(28), D(20), D(48), D(48)));
        Ui.Text(g, Text, new Rectangle(D(88), D(15), w - D(342), D(33)), D(23), Ui.Ink, true);
        int running = cards.Count(c => c.Entry.State.Phase == Phase.Running);
        string sub = loading ? "Tools werden gesucht …" : cards.Count == 0 ? "Deine Simulator-Tools"
            : $"{running} von {cards.Count} {(cards.Count == 1 ? "Tool" : "Tools")} aktiv";
        Ui.Text(g, sub, new Rectangle(D(89), D(47), w - D(342), D(24)), D(14), Ui.Muted);
        if (cards.Count > 0)
        {
            Ui.Box(g, searchBounds, D(10), Ui.Card, search.Focused ? Ui.Blue : Ui.Edge);
            Ui.Text(g, "\uE721", new Rectangle(searchBounds.Left, searchBounds.Top, D(40), D(40)),
                D(16), Ui.Muted, center: true, symbol: true);
        }
        string left = notice ?? (problem != null ? "Ordner nicht verfügbar" :
            loading ? "Suche läuft …" : $"Zuletzt geprüft um {updated:HH:mm:ss} Uhr");
        Ui.Text(g, left, new Rectangle(D(30), h - D(47), w - D(316), D(46)), D(13),
            notice != null ? Ui.Amber : Ui.Muted);
        Ui.Text(g, "Verknüpfungen hierher ziehen", new Rectangle(w - D(288), h - D(47), D(258), D(46)),
            D(13), Ui.Muted, right: true);
    }

    private void PaintEmpty(object? sender, PaintEventArgs e)
    {
        if (cards.Any(Matches)) return;
        var g = e.Graphics;
        int mid = grid.Height / 2, width = grid.ClientSize.Width;
        Ui.Box(g, grid.ClientRectangle, D(16), Ui.Bar, Ui.Edge);
        bool filtered = cards.Count > 0;
        string glyph = problem != null ? "\uE7BA" : filtered ? "\uE721" : Ui.Folder;
        string title = loading ? "Tools werden gesucht …" : problem != null ? "Ordner nicht lesbar" :
            filtered ? "Keine passenden Tools" : "Dein erstes Tool hinzufügen";
        string hint = problem ?? (filtered ? "Ändere die Suche oder den Filter." :
            "Ziehe Verknüpfungen (.lnk oder .url) hierher oder lege sie im Tools-Ordner ab.");
        var tile = new Rectangle((width - D(64)) / 2, mid - D(108), D(64), D(64));
        Ui.Box(g, tile, D(18), Color.FromArgb(22, 57, 78));
        Ui.Text(g, glyph, tile, D(30), Ui.Blue, center: true, symbol: true);
        Ui.Text(g, title, new Rectangle(0, mid - D(32), width, D(36)), D(22), Ui.Ink, true, true);
        if (!loading)
            Ui.Text(g, hint, new Rectangle(D(15), mid + D(8), width - D(30), D(30)), D(15), Ui.Muted, center: true);
    }

    private void ActivateTool(Entry entry)
    {
        var (tool, displayed) = entry;
        try
        {
            // The process may have changed between the last poll and the user's click.
            var fresh = pending.Merge(tool, new Processes([tool]).Inspect(tool), Environment.TickCount64);
            if (fresh.CanFocus)
                Processes.Focus(tool, fresh);
            else if (fresh.Phase == Phase.Running)
                Notify("Das Tool läuft ohne sichtbares Fenster. Bitte im Infobereich öffnen.");
            else if (displayed.Phase == Phase.Running)
                Notify("Das Tool wurde inzwischen beendet.");
            else if (displayed.CanStart && fresh.CanStart)
            {
                Shortcuts.Launch(tool);
                pending.Add(tool, Environment.TickCount64);
                foreach (var card in cards)
                {
                    var item = card.Entry;
                    var state = pending.Merge(item.Tool, item.State, Environment.TickCount64);
                    if (state != item.State) card.UpdateEntry(item with { State = state });
                }
            }
        }
        catch (InvalidOperationException e) { Notify(e.Message); }
        catch (Exception e) { Error(e); }
        finally { watcher.Signal(); }
    }

    private void ShowMenu(Tool tool, Control anchor)
    {
        menu.Items.Clear();
        menu.Items.Add("Prozess zuordnen …", null, (_, _) =>
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Welche EXE läuft nach dem Start?", Filter = "Programm (*.exe)|*.exe",
                CheckFileExists = true, Multiselect = false
            };
            if (dialog.ShowDialog(this) == DialogResult.OK) SetOverride(tool, dialog.FileName);
        });
        menu.Items.Add("Automatische Erkennung", null, (_, _) => SetOverride(tool, null))
            .Enabled = tool.HasOverride;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Im Ordner anzeigen", null, (_, _) => OpenFolder(tool.Link));
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void SetOverride(Tool tool, string? exe)
    {
        try { Shortcuts.SetOverride(tool.Link, exe); watcher.Signal(); }
        catch (Exception e) { Error(e); }
    }

    private void OpenFolder(string? select = null)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using var process = Process.Start(select == null
                ? new ProcessStartInfo(folder) { UseShellExecute = true }
                : new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    "explorer.exe"), $"/select,\"{select}\"") { UseShellExecute = false });
        }
        catch (Exception e) { Error(e); }
    }

    private static string[] DroppedLinks(DragEventArgs e) =>
        e.Data?.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(Shortcuts.Supported).ToArray() : [];

    private void Import(string[] files)
    {
        int added = 0;
        try
        {
            Directory.CreateDirectory(folder);
            foreach (string file in files)
            {
                var dest = Path.Combine(folder, Path.GetFileName(file));
                if (File.Exists(dest)) continue;
                File.Copy(file, dest, overwrite: false);
                added++;
            }
            Notify($"{added} hinzugefügt, {files.Length - added} bereits vorhanden.");
            filter = 0;
            search.Clear();
        }
        catch (Exception e) { Error(e); }
        finally { watcher.Signal(); }
    }

    private void RefreshTools()
    {
        watcher.Signal();
        Notify("Verknüpfungen werden aktualisiert …");
    }

    private void Notify(string message)
    {
        notice = message;
        noticeUntil = Environment.TickCount64 + 4000;
        Invalidate();
    }

    private void Error(Exception e) => MessageBox.Show(this, e.Message, Text,
        MessageBoxButtons.OK, MessageBoxIcon.Warning);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5) { RefreshTools(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
        if (keyData == Keys.Escape) { filter = 0; search.Clear(); Arrange(true); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { watcher.Signal(quit: true); menu.Dispose(); tips.Dispose(); }
        base.Dispose(disposing);
    }
}
