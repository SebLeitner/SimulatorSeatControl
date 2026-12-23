namespace SeatControl;

internal sealed partial class MainWindow
{
    private readonly MonitorLock monitorLock;
    private readonly ActionButton lockButton = new("Lock aus", "\uE785");
    private readonly ContextMenuStrip lockMenu = new();

    private void InitMonitorLock()
    {
        lockButton.BackColor = Ui.Bar;
        lockButton.Click += (_, _) =>
        {
            if (monitorLock.Active)
            {
                monitorLock.Stop();
                RefreshLockButton();
                Notify("MonitorLock deaktiviert.");
            }
            else if (settings.ProtectedMonitor != null
                && Screen.AllScreens.Any(s => s.DeviceName == settings.ProtectedMonitor))
                StartMonitorLock();
            else lockMenu.Show(lockButton, new Point(0, lockButton.Height));
        };
        lockMenu.Opening += (_, _) => FillLockMenu();
        lockButton.ContextMenuStrip = lockMenu;
        Controls.Add(lockButton);
        RefreshLockButton();
    }

    private void RefreshLockButton()
    {
        bool on = monitorLock.Active;
        lockButton.Text = on ? "Lock an" : "Lock aus";
        lockButton.Glyph = on ? "\uE72E" : "\uE785";
        lockButton.Kind = on ? ButtonStyle.Focus : ButtonStyle.Normal;
        lockButton.AccessibleName = on ? "MonitorLock deaktivieren" : "MonitorLock aktivieren";
        tips.SetToolTip(lockButton,
            $"MonitorLock {(on ? "aktiv" : "inaktiv")}\n" +
            $"Monitor: {settings.ProtectedMonitor ?? "Noch nicht gewählt"}\n" +
            "Klick: ein/aus · Rechtsklick: Monitor und Ausnahmen");
        lockButton.Invalidate();
    }

    private void StartMonitorLock()
    {
        if (settings.ProtectedMonitor == null) return;
        if (monitorLock.Start(settings.ProtectedMonitor, settings.MonitorExceptions))
            Notify("MonitorLock aktiv: " + settings.ProtectedMonitor);
        else Notify("MonitorLock nicht gestartet. Mindestens zwei Monitore und Fensterereignisse erforderlich.");
        RefreshLockButton();
    }

    private void OnLockStopped(string reason)
    {
        RefreshLockButton();
        Notify(reason);
    }

    private void FillLockMenu()
    {
        // Dispose the old menu items on rebuilding.
        foreach (ToolStripItem item in lockMenu.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
        lockMenu.Items.Clear();
        lockMenu.Items.Add(new ToolStripMenuItem("Geschützten Monitor wählen") { Enabled = false });
        var screens = Screen.AllScreens;
        foreach (var screen in screens.OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y))
        {
            var b = screen.Bounds;
            var item = new ToolStripMenuItem($"{screen.DeviceName} · {b.Width} × {b.Height} · {b.X}/{b.Y}"
                + (screen.Primary ? " · Hauptmonitor" : ""))
            {
                Checked = screen.DeviceName == settings.ProtectedMonitor,
                Enabled = screens.Length >= 2
            };
            item.Click += (_, _) =>
            {
                settings.ProtectedMonitor = screen.DeviceName;
                SaveLayout();
                StartMonitorLock();
            };
            lockMenu.Items.Add(item);
        }
        lockMenu.Items.Add(new ToolStripSeparator());
        lockMenu.Items.Add("Ausnahmen bearbeiten …", null, (_, _) => EditMonitorExceptions());
        lockMenu.Items.Add(new ToolStripMenuItem("MSFS 2020/2024 sind immer erlaubt") { Enabled = false });
    }

    private void EditMonitorExceptions()
    {
        using var dialog = new Form
        {
            Text = "MonitorLock · erlaubte Prozesse", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(D(440), D(310)), FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, BackColor = Ui.Canvas, ForeColor = Ui.Ink,
            AutoScaleMode = AutoScaleMode.None, ShowInTaskbar = false
        };
        var label = new Label
        {
            Text = "Eine EXE pro Zeile, z. B. BeyondATC.exe.\nMSFS und seine eigenen Popouts sind bereits ausgenommen.",
            Bounds = new Rectangle(D(18), D(15), D(404), D(52))
        };
        var input = new TextBox
        {
            Multiline = true, ScrollBars = ScrollBars.Vertical, BackColor = Ui.Card, ForeColor = Ui.Ink,
            Text = string.Join(Environment.NewLine, settings.MonitorExceptions),
            AccessibleName = "Erlaubte Prozesse", Bounds = new Rectangle(D(18), D(73), D(404), D(174))
        };
        var save = new ActionButton("Speichern", kind: ButtonStyle.Primary)
        { DialogResult = DialogResult.OK, Bounds = new Rectangle(D(308), D(260), D(114), D(34)), BackColor = Ui.Canvas };
        var cancel = new ActionButton("Abbrechen")
        { DialogResult = DialogResult.Cancel, Bounds = new Rectangle(D(188), D(260), D(112), D(34)), BackColor = Ui.Canvas };
        dialog.Controls.AddRange([label, input, save, cancel]);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        settings.MonitorExceptions = input.Lines.Select(p => p.Trim()).Where(p => p.Length != 0
            && !p.Any(c => c is '/' or '\\' or '*' or '?' or ':'))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SaveLayout();
        if (monitorLock.Active) StartMonitorLock();
    }
}
