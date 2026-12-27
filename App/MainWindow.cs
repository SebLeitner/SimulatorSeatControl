using System.Diagnostics;

namespace SeatControl;

internal sealed partial class MainWindow : Form
{
    private readonly string folder;
    private readonly MonitorLoop watcher;
    private readonly PendingStarts pending = new();
    private readonly List<ToolCard> cards = [];
    private readonly ActionButton open = new("", Ui.Folder);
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
        settings = DashboardSettings.Load(folder);
        monitorLock = new MonitorLock(OnLockStopped, Notify);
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
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(Math.Min(area.Width, D(1220)), Math.Min(area.Height, D(666)));

        open.BackColor = reload.BackColor = Ui.Bar;
        open.AccessibleName = "Tools-Ordner";
        open.Click += (_, _) => OpenFolder();
        reload.AccessibleName = "Aktualisieren";
        reload.Click += (_, _) => RefreshTools();
        tips.SetToolTip(open, "Tools-Ordner öffnen\n" + folder);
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
        InitShelves();
        InitDashboard();
        InitMonitorLock();
        InitObsHotkeys(monitor);
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => BeginInvoke(() => Arrange());
        Shown += (_, _) => { Arrange(); if (monitor) watcher.Start(); };
        FormClosed += (_, _) => watcher.Signal(quit: true);
        Arrange();
    }

    private int D(int n) => this.Px(n);

    internal void Render(Entry[] entries, string? error = null)
    {
        if (IsDisposed || dragging != null) return;
        if (!stopping && runs.Count > 0) RefreshRuns();
        entries = settings.Sorted(folder, entries);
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
                var card = new ToolCard(merged, ActivateTool, ShowMenu, BeginReorder);
                card.Customize(settings.Titles.GetValueOrDefault(Key(item.Tool)), settings.Icons.GetValueOrDefault(Key(item.Tool)));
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
        if (tool.Kind != current) return false;
        if (filter != 0 && filter != Group(state)) return false;
        string term = search.Text.Trim();
        return card.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || tool.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || tool.Caption.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || Category(card).Contains(term, StringComparison.CurrentCultureIgnoreCase);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        using var band = new SolidBrush(Ui.Bar);
        int height = toolbarHeight;
        g.FillRectangle(band, 0, 0, w, height);
        using var edge = new Pen(Ui.Edge);
        g.DrawLine(edge, 0, height - 1, w, height - 1);
        if (Icon != null) g.DrawIcon(Icon, new Rectangle(D(18), D(14), D(38), D(38)));
        Ui.Text(g, Text, new Rectangle(D(67), D(8), D(188), D(27)), D(17), Ui.Ink, true);
        int running = cards.Count(c => c.Entry.State.Phase == Phase.Running);
        string sub = loading ? "Tools werden gesucht …" : cards.Count == 0 ? "Deine Simulator-Tools"
            : $"{running} von {cards.Count(c => c.Entry.Tool.Kind == Shelf.Programs)} Programme aktiv";
        Ui.Text(g, sub, new Rectangle(D(68), D(34), D(185), D(21)), D(12), Ui.Muted);
        if (Populated)
        {
            Ui.Box(g, searchBounds, D(10), Ui.Card, search.Focused ? Ui.Blue : Ui.Edge);
            Ui.Text(g, "\uE721", new Rectangle(searchBounds.Left, searchBounds.Top, D(40), D(40)),
                D(16), Ui.Muted, center: true, symbol: true);
        }
        string left = notice ?? (problem != null ? "Ordner nicht verfügbar" :
            loading ? "Suche läuft …" : $"Zuletzt geprüft um {updated:HH:mm:ss} Uhr");
        Ui.Text(g, left, new Rectangle(D(20), h - D(44), w - D(360), D(44)), D(13),
            notice != null ? Ui.Amber : Ui.Muted);
        Ui.Text(g, "Kachelgröße", new Rectangle(scale.Left - D(100), h - D(44), D(94), D(44)),
            D(13), Ui.Muted, right: true);
    }

    private void PaintEmpty(object? sender, PaintEventArgs e)
    {
        if (cards.Any(Matches)) return;
        var g = e.Graphics;
        int mid = grid.Height / 2, width = grid.ClientSize.Width;
        Ui.Box(g, grid.ClientRectangle, D(16), Ui.Bar, Ui.Edge);
        bool filtered = Populated;
        string glyph = problem != null ? "\uE7BA" : filtered ? "\uE721" : Ui.Folder;
        string title = loading ? "Tools werden gesucht …" : problem != null ? "Ordner nicht lesbar" :
            filtered ? "Keine Treffer" : AddCaption;
        string hint = problem ?? (filtered ? "Ändere die Suche oder den Filter." :
            $"Verknüpfung hierher ziehen oder in Tools\\{LibraryLinks.Names[(int)current]} ablegen.");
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
        if (tool.Kind != Shelf.Programs)
        {
            try { Shortcuts.Launch(tool); }
            catch (Exception e) { Error(e); }
            return;
        }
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
        menu.Items.Add("Anzeigename ändern …", null, (_, _) => Customize(tool, false));
        menu.Items.Add("Symbol auswählen …", null, (_, _) => Customize(tool, true));
        menu.Items.Add("Name und Symbol zurücksetzen", null, (_, _) =>
        {
            settings.Titles.Remove(Key(tool));
            settings.Icons.Remove(Key(tool));
            ApplyStyle(tool);
        });
        menu.Items.Add(new ToolStripSeparator());
        if (tool.Kind == Shelf.Programs)
        {
            var simulator = new ToolStripMenuItem("MSFS 2020 zuordnen")
            {
                Checked = tool.ByName && string.Equals(tool.Watch, "FlightSimulator.exe", StringComparison.OrdinalIgnoreCase),
                ToolTipText = "FlightSimulator.exe anhand des Prozessnamens erkennen. Die Startverknüpfung bleibt erhalten."
            };
            simulator.Click += (_, _) => SetOverride(tool, Shortcuts.Msfs2020);
            menu.Items.Add(simulator);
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
        }
        menu.Items.Add("Im Ordner anzeigen", null, (_, _) => OpenFolder(tool.Link));
        menu.Items.Add("Alphabetisch sortieren", null, (_, _) =>
        {
            settings.Order.Clear();
            SaveLayout();
            Render(cards.Select(c => c.Entry).OrderBy(e => Path.GetFileName(e.Tool.Link),
                StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Tool.Link, StringComparer.OrdinalIgnoreCase).ToArray());
        }).Enabled = settings.Order.Count > 0;
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void SetOverride(Tool tool, string? exe)
    {
        try
        {
            Shortcuts.SetOverride(tool.Link, exe);
            watcher.Signal();
            if (exe == Shortcuts.Msfs2020) Notify("MSFS 2020 zugeordnet · FlightSimulator.exe");
        }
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
        e.Data?.GetData(DataFormats.FileDrop) is string[] files ? files : [];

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
        if (disposing) foreach (var run in runs) run.Dispose();
        if (disposing) { DisposeObsHotkeys(); watcher.Signal(quit: true); monitorLock.Dispose(); lockMenu.Dispose(); profileMenu.Dispose(); saveTimer.Dispose(); menu.Dispose(); tips.Dispose(); }
        base.Dispose(disposing);
    }
}

