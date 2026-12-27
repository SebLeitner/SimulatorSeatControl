using System.Diagnostics;

namespace SeatControl;

internal sealed partial class MainWindow
{
    private Shelf current;
    private readonly ActionButton[] shelves = [new("Programme"), new("Firefox-Favoriten"), new("Ordner")];
    private readonly ActionButton addLink = new("", "\uE710");
    private readonly ActionButton profiles = new("Startprofile", "\uE768", ButtonStyle.Primary);
    private readonly ContextMenuStrip profileMenu = new();
    private CancellationTokenSource? launching;
    private int toolbarHeight;
    private bool Populated => cards.Any(c => c.Entry.Tool.Kind == current);
    private string Key(Tool t) => Path.GetRelativePath(folder, t.Link);

    private void InitShelves()
    {
        for (int i = 0; i < shelves.Length; i++)
        {
            var shelf = (Shelf)i;
            shelves[i].Click += (_, _) => SelectShelf(shelf);
            shelves[i].BackColor = Ui.Bar;
            Controls.Add(shelves[i]);
        }
        addLink.AccessibleName = "Hinzufügen";
        addLink.BackColor = Ui.Bar;
        addLink.Click += (_, _) => AddLink();
        emptyAction.Click += (_, _) =>
        {
            if (problem != null) RefreshTools();
            else if (!Populated) AddLink();
            else { filter = 0; search.Clear(); Arrange(true); }
        };
        profiles.BackColor = Ui.Bar;
        profiles.Click += (_, _) =>
        {
            if (launching != null) launching.Cancel();
            else ProfileMenu();
        };
        stopProfile.Click += async (_, _) => await ChooseRunToStop();
        Controls.AddRange([addLink, profiles, stopProfile]);
        tips.SetToolTip(addLink, AddCaption);
        FormClosing += (_, _) => launching?.Cancel();
    }

    private void SelectShelf(Shelf shelf)
    {
        current = shelf;
        tips.SetToolTip(addLink, AddCaption);
        filter = 0;
        search.Clear();
        Arrange(true);
    }

    private void PlaceShelves(int margin)
    {
        int x = margin;
        for (int i = 0; i < shelves.Length; i++)
        {
            var tab = shelves[i];
            int count = cards.Count(c => (int)c.Entry.Tool.Kind == i);
            tab.Text = (i == 1 ? "Firefox-Favoriten" : LibraryLinks.Names[i]) + $"  {count}";
            tab.Kind = (int)current == i ? ButtonStyle.Selected : ButtonStyle.Flat;
            tab.SetBounds(x, D(63), D(i == 1 ? 171 : i == 0 ? 136 : 95), D(36));
            tab.Invalidate();
            x = tab.Right + D(4);
        }
        addLink.SetBounds(x + D(5), D(63), D(38), D(36));
        profiles.SetBounds(ClientSize.Width - margin - D(160), D(63), D(160), D(36));
        stopProfile.SetBounds(profiles.Left - D(164), D(63), D(156), D(36));
        int obsWidth = ClientSize.Width >= D(860) ? D(96) : D(32);
        obsButton.SetBounds(addLink.Right + D(4), D(63), obsWidth, D(36));
        stopProfile.Visible = stopProfile.Left >= obsButton.Right + D(6);
    }

    private string AddCaption => current switch
    {
        Shelf.Firefox => "Favorit hinzufügen",
        Shelf.Folders => "Ordner verknüpfen",
        _ => "Programm hinzufügen"
    };

    private bool Prompt(string title, string label, ref string value)
    {
        using var form = DialogWindow(title, 480, 153);
        var input = new TextBox { Text = value, BackColor = Ui.Card, ForeColor = Ui.Ink,
            Bounds = new Rectangle(D(18), D(50), D(444), D(32)), AccessibleName = label };
        form.Controls.Add(new Label { Text = label, Bounds = new Rectangle(D(18), D(16), D(444), D(28)) });
        form.Controls.Add(input);
        DialogButtons(form, 480, 153);
        if (form.ShowDialog(this) != DialogResult.OK) return false;
        value = input.Text.Trim();
        return true;
    }

    private Form DialogWindow(string title, int width, int height) => new()
    {
        Text = title, BackColor = Ui.Canvas, ForeColor = Ui.Ink, StartPosition = FormStartPosition.CenterParent,
        ClientSize = new Size(D(width), D(height)), FormBorderStyle = FormBorderStyle.FixedDialog,
        AutoScaleMode = AutoScaleMode.None, ShowInTaskbar = false, MaximizeBox = false, MinimizeBox = false
    };

    private void DialogButtons(Form form, int w, int h)
    {
        var ok = new ActionButton("OK", kind: ButtonStyle.Primary) { DialogResult = DialogResult.OK };
        var cancel = new ActionButton("Abbrechen") { DialogResult = DialogResult.Cancel };
        ok.SetBounds(D(w-124), D(h-52), D(106), D(34));
        cancel.SetBounds(D(w-245), D(h-52), D(110), D(34));
        form.Controls.AddRange([ok,cancel]);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
    }

    private void AddLink()
    {
        try
        {
            if (current == Shelf.Firefox)
            {
                string address = "https://";
                if (!Prompt("Firefox-Favorit", "Internetadresse (HTTP oder HTTPS)", ref address)) return;
                AddBookmark(address);
            }
            else if (current == Shelf.Folders)
            {
                using var dialog = new FolderBrowserDialog { Description = "Ordner verknüpfen" };
                if (dialog.ShowDialog(this) == DialogResult.OK) Import([dialog.SelectedPath]);
            }
            else
            {
                using var dialog = new OpenFileDialog { Filter = "Programme und Links|*.exe;*.lnk;*.url",
                    Multiselect = true, DereferenceLinks = false };
                if (dialog.ShowDialog(this) == DialogResult.OK) Import(dialog.FileNames);
            }
        }
        catch (Exception e) { Error(e); }
    }

    private void AddBookmark(string address)
    {
        if (!LibraryLinks.Web(address)) throw new ArgumentException("Bitte eine HTTP- oder HTTPS-Adresse angeben.");
        string name = new Uri(address).Host;
        if (!Prompt("Firefox-Favorit", "Name des Favoriten", ref name)) return;
        LibraryLinks.Bookmark(folder, name, address);
        SelectShelf(Shelf.Firefox);
        watcher.Signal();
    }

    private static string? DroppedUrl(DragEventArgs e)
    {
        var text = (e.Data?.GetData(DataFormats.UnicodeText) as string)?.Trim();
        return LibraryLinks.Web(text) ? text : null;
    }

    private void Import(string[] files)
    {
        int added = 0;
        var errors = new List<string>();
        var next = current;
        foreach (var file in files)
        {
            try { next = LibraryLinks.Import(folder, file); added++; }
            catch (Exception e) { errors.Add(Path.GetFileName(file) + " · " + e.Message); }
        }
        SelectShelf(next);
        watcher.Signal();
        if (errors.Count != 0) Error(new IOException(string.Join(Environment.NewLine, errors.Take(6))));
        else Notify($"{added} hinzugefügt.");
    }

    private void Customize(Tool tool, bool image)
    {
        string key = Key(tool);
        if (image)
        {
            using var select = new OpenFileDialog { Filter = "Symbole|*.png;*.ico;*.jpg;*.jpeg" };
            if (select.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                using var preview = ToolCard.LoadImage(select.FileName);
                settings.Icons[key] = select.FileName;
            }
            catch (Exception) { Notify("Symbol konnte nicht gelesen werden."); return; }
        }
        else
        {
            string name = settings.Titles.GetValueOrDefault(key, tool.Name);
            if (!Prompt("Kachel umbenennen", "Anzeigename", ref name)) return;
            if (name.Length == 0) settings.Titles.Remove(key);
            else settings.Titles[key] = name;
        }
        ApplyStyle(tool);
    }

    private void ApplyStyle(Tool tool)
    {
        SaveLayout();
        var tile = cards.FirstOrDefault(c => c.Entry.Tool.Link == tool.Link);
        tile?.Customize(settings.Titles.GetValueOrDefault(Key(tool)), settings.Icons.GetValueOrDefault(Key(tool)));
        Arrange();
    }
}
