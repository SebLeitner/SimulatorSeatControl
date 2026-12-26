namespace SeatControl;

internal sealed partial class MainWindow
{
    private readonly DashboardSettings settings;
    private readonly ActionButton compact = new("Kompakt", "\uECA5");
    private readonly ActionButton symbols = new("Symbole", "\uE80A");
    private readonly TrackBar scale = new()
    {
        Minimum = DashboardSettings.Minimum, Maximum = DashboardSettings.Maximum, TickStyle = TickStyle.None,
        AutoSize = false, BackColor = Ui.Canvas, AccessibleName = "Kachelgröße", SmallChange = 1, LargeChange = 10
    };
    private readonly ActionButton resetScale = new("100 %", kind: ButtonStyle.Flat);
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 300 };
    private readonly List<Label> headings = [];
    private ToolCard? dragging, dropTarget;
    private long nextScroll;
    private bool twoLines;

    private void InitDashboard()
    {
        compact.Click += (_, _) => SetView(false);
        symbols.Click += (_, _) => SetView(true);
        scale.Value = settings.Zoom;
        scale.ValueChanged += (_, _) =>
        {
            settings.Zoom = scale.Value;
            saveTimer.Stop();
            saveTimer.Start();
            Arrange(true);
        };
        resetScale.Click += (_, _) => scale.Value = 100;
        tips.SetToolTip(resetScale, "Kachelgröße auf 100 % zurücksetzen");
        tips.SetToolTip(compact, "Alle Tools in deiner Reihenfolge anzeigen");
        tips.SetToolTip(symbols, "Symbole nach Unterordnern gruppieren");
        tips.SetToolTip(scale, "Kachelgröße ändern");
        saveTimer.Tick += (_, _) => SaveLayout();
        FormClosing += (_, _) => { if (saveTimer.Enabled) SaveLayout(); };
        Controls.AddRange([compact, symbols, scale, resetScale]);
        AllowDrop = true;
        DragEnter += DragPreview;
        DragOver += DragPreview;
        DragLeave += (_, _) => Highlight(null);
        DragDrop += (_, e) =>
        {
            if (dragging == null)
            {
                try
                {
                    if (DroppedLinks(e) is { Length: > 0 } files) Import(files);
                    else if (DroppedUrl(e) is string url) AddBookmark(url);
                }
                catch (Exception ex) { Error(ex); }
            }
            else if (Hit(e) is ToolCard destination) Reorder(dragging, destination);
        };
    }

    private void SaveLayout()
    {
        saveTimer.Stop();
        try { settings.Save(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify("Ansicht konnte nicht gespeichert werden. Schreibrechte für Tools prüfen.");
        }
    }

    private void SetView(bool value)
    {
        settings.Symbols = value;
        SaveLayout();
        Arrange(true);
    }

    private string Category(ToolCard card)
    {
        string part = Path.GetDirectoryName(Key(card.Entry.Tool)) ?? "";
        var parts = part.Split(Path.DirectorySeparatorChar);
        return LibraryLinks.Reserved(parts[0]) ? parts.ElementAtOrDefault(1) ?? "" : part;
    }

    private void BeginReorder(ToolCard source)
    {
        dragging = source;
        try { source.DoDragDrop(new DataObject("SeatControl.Tile", "move"), DragDropEffects.Move); }
        finally { Highlight(null); dragging = null; }
    }

    private void Highlight(ToolCard? tile)
    {
        if (dropTarget == tile) return;
        dropTarget?.MarkDrop(false);
        dropTarget = tile;
        tile?.MarkDrop(true);
    }

    private ToolCard? Hit(DragEventArgs e) =>
        grid.GetChildAtPoint(grid.PointToClient(new Point(e.X, e.Y)), GetChildAtPointSkip.Invisible) as ToolCard;

    private void DragPreview(object? sender, DragEventArgs e)
    {
        if (dragging == null)
        {
            e.Effect = DroppedLinks(e).Length > 0 || DroppedUrl(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
            return;
        }
        var p = grid.PointToClient(new Point(e.X, e.Y));
        if (grid.VerticalScroll.Visible && grid.ClientRectangle.Contains(p) && Environment.TickCount64 >= nextScroll)
        {
            int delta = p.Y < D(27) ? -D(28) : p.Y > grid.ClientSize.Height - D(27) ? D(28) : 0;
            if (delta != 0)
            {
                grid.AutoScrollPosition = new Point(0, Math.Max(0, -grid.AutoScrollPosition.Y + delta));
                nextScroll = Environment.TickCount64 + 80;
            }
        }
        var tile = Hit(e);
        if (tile == dragging || (tile != null && settings.Symbols && Category(tile) != Category(dragging)))
            tile = null;
        Highlight(tile);
        e.Effect = tile != null ? DragDropEffects.Move : DragDropEffects.None;
    }

    internal void Reorder(ToolCard source, ToolCard destination)
    {
        int from = cards.IndexOf(source), to = cards.IndexOf(destination);
        if (from < 0 || to < 0 || from == to) return;
        if (settings.Symbols && Category(source) != Category(destination)) return;
        cards.RemoveAt(from);
        cards.Insert(to, source);
        settings.Order = cards.Select(c => Path.GetRelativePath(folder, c.Entry.Tool.Link)).ToList();
        SaveLayout();
        Arrange();
    }

    private int PositionToolbar(int margin)
    {
        int w = ClientSize.Width;
        bool populated = Populated;
        PlaceShelves(margin);
        twoLines = populated && current == Shelf.Programs && w < D(1290);
        reload.SetBounds(w - margin - D(38), D(14), D(38), D(38));
        open.SetBounds(reload.Left - D(48), D(14), D(38), D(38));
        symbols.SetBounds(open.Left - D(118), D(14), D(104), D(38));
        compact.SetBounds(symbols.Left - D(109), D(14), D(104), D(38));
        lockButton.SetBounds(compact.Left - D(106), D(14), D(100), D(38));
        symbols.Kind = settings.Symbols ? ButtonStyle.Selected : ButtonStyle.Flat;
        compact.Kind = settings.Symbols ? ButtonStyle.Flat : ButtonStyle.Selected;
        foreach (var button in new[] { symbols, compact })
        {
            button.BackColor = Ui.Bar;
            button.Invalidate();
        }

        string[] names = ["Alle", "Läuft", "Bereit", "Prüfen"];
        int x = twoLines ? margin : D(259), y = twoLines ? D(108) : D(14);
        for (int i = 0; i < tabs.Length; i++)
        {
            var tab = tabs[i];
            int count = cards.Count(c => c.Entry.Tool.Kind == Shelf.Programs && (i == 0 || Group(c.Entry.State) == i));
            tab.Text = $"{names[i]}  {count}";
            tab.Kind = i == filter ? ButtonStyle.Selected : ButtonStyle.Flat;
            tab.Visible = populated && current == Shelf.Programs;
            tab.BackColor = Ui.Bar;
            tab.SetBounds(x, y, D(i == 0 ? 76 : 88), D(38));
            tab.Invalidate();
            x = tab.Right + D(3);
        }

        if (current != Shelf.Programs) { x = D(254); if (w < D(875)) { twoLines = true; y = D(108); x = margin; } }
        int right = twoLines ? w - margin : lockButton.Left - D(18);
        int sw = Math.Min(D(258), Math.Max(D(116), right - x - D(6)));
        searchBounds = new Rectangle(right - sw, y, sw, D(38));
        search.Visible = populated;
        clear.Visible = populated && search.Text.Length != 0;
        search.SetBounds(searchBounds.Left + D(35), y + (D(38) - search.PreferredHeight) / 2,
            sw - D(69), search.PreferredHeight);
        clear.SetBounds(right - D(34), y + D(4), D(30), D(30));
        int bottom = ClientSize.Height - D(39);
        resetScale.Text = $"{settings.Zoom} %";
        resetScale.SetBounds(w - margin - D(63), bottom, D(63), D(34));
        scale.SetBounds(resetScale.Left - D(145), bottom + D(6), D(140), D(26));
        toolbarHeight = D(twoLines ? 155 : 109);
        return toolbarHeight + D(12);
    }

    private void Arrange(bool resetScroll = false)
    {
        if (layoutBusy || Disposing || IsDisposed) return;
        layoutBusy = true;
        grid.SuspendLayout();
        try
        {
            int margin = D(18), top = PositionToolbar(margin);
            grid.SetBounds(margin, top, Math.Max(1, ClientSize.Width - 2 * margin),
                Math.Max(1, ClientSize.Height - top - D(44)));
            if (resetScroll) grid.AutoScrollPosition = Point.Empty;
            bool grouped = settings.Symbols && cards.Any(c => c.Entry.Tool.Kind == current && Category(c) != "");
            int gap = D(settings.Symbols ? 6 : 10);
            int h = D((settings.Symbols ? 78 : 114) * settings.Zoom / 100);
            int header = grouped ? D(31) : 0;
            var groups = cards.Where(Matches).GroupBy(c => grouped ? Category(c) : "")
                .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).ToArray();
            int Columns(int available) => DashboardLayout.Columns(available, gap, DeviceDpi, settings.Zoom, settings.Symbols);
            int HeightFor(int cols) => Math.Max(0, groups.Sum(g => header + ((g.Count() + cols - 1) / cols) * (h + gap)) - gap);
            int usable = grid.Width;
            if (HeightFor(Columns(usable)) > grid.Height)
                usable = Math.Max(1, usable - SystemInformation.VerticalScrollBarWidth - D(4));
            int cols = Columns(usable), width = (usable - (cols - 1) * gap) / cols;
            int total = HeightFor(cols);
            grid.AutoScrollMinSize = new Size(0, total);
            int y = Math.Max(grid.AutoScrollPosition.Y, Math.Min(0, grid.Height - total));
            foreach (var card in cards) card.Visible = Matches(card);
            int used = 0, index = 0;
            foreach (var category in groups)
            {
                if (grouped)
                {
                    if (headings.Count == used)
                    {
                        var heading = new Label
                        {
                            AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false,
                            ForeColor = Ui.Muted, BackColor = Ui.Canvas, AutoEllipsis = true
                        };
                        headings.Add(heading);
                        grid.Controls.Add(heading);
                    }
                    var label = headings[used++];
                    label.Text = $"{(category.Key == "" ? "Allgemein" : category.Key)}   ·   {category.Count()}";
                    label.Visible = true;
                    label.SetBounds(0, y, usable, header);
                    y += header;
                }
                int i = 0;
                foreach (var card in category)
                {
                    card.TabIndex = index++;
                    card.SetAppearance(settings.Symbols, settings.Zoom);
                    card.SetBounds(i % cols * (width + gap), y + i / cols * (h + gap), width, h);
                    i++;
                }
                y += (i + cols - 1) / cols * (h + gap);
            }
            for (; used < headings.Count; used++) headings[used].Visible = false;
            emptyAction.Visible = groups.Length == 0 && !loading;
            emptyAction.Text = problem != null ? "Erneut versuchen" : Populated ? "Alle anzeigen" : "Hinzufügen";
            emptyAction.SetBounds((grid.Width - D(168)) / 2, grid.Height / 2 + D(56), D(168), D(40));
            grid.Invalidate();
            Invalidate();
        }
        finally
        {
            grid.ResumeLayout();
            layoutBusy = false;
        }
    }
}

