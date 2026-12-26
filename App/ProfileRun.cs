using System.ComponentModel;
using System.Diagnostics;

namespace SeatControl;

// Keep the shell's original handles. A later match by path, name or PID could be another instance.
internal sealed class ProfileRun(string name, int number) : IDisposable
{
    internal sealed record ProgramInstance(string Title, Process Process)
    {
        public override string ToString() => $"{Title}  ·  PID {Process.Id}";

        internal bool Running
        {
            get
            {
                try { return !Process.HasExited; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return false; }
            }
        }

        internal async Task CloseAsync(Func<ProgramInstance, bool> allowForce)
        {
            if (!Running) return;
            try
            {
                Process.Refresh();
                if (Process.CloseMainWindow())
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    try { await Process.WaitForExitAsync(timeout.Token); return; }
                    catch (OperationCanceledException) { }
                }
                if (Running && allowForce(this) && Running)
                {
                    Process.Kill();
                    await Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or TimeoutException)
            {
                // A failed request stays visible for retry if the original process is still alive.
            }
        }
    }

    private readonly List<ProgramInstance> programs = [];
    internal IReadOnlyList<ProgramInstance> Programs => programs;
    private readonly DateTime started = DateTime.Now;
    public override string ToString() => $"{name}  ·  {started:HH:mm:ss}  ·  #{number}";

    internal void Launch(Tool tool, string title)
    {
        var before = DateTime.UtcNow;
        var process = Shortcuts.Start(tool);
        if (process == null) return;
        try
        {
            if (!Shortcuts.DirectProgram(tool) || process.HasExited ||
                process.StartTime.ToUniversalTime() < before ||
                !string.Equals(Processes.ImagePath(process.Id), tool.Target, StringComparison.OrdinalIgnoreCase))
                return;
            programs.Insert(0, new ProgramInstance(title, process));
            process = null; // Ownership transferred to this run, newest first.
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // A launcher may have exited already or Windows may deny access. Never guess its successor.
        }
        finally { process?.Dispose(); }
    }

    internal void RemoveExited()
    {
        programs.RemoveAll(item =>
        {
            if (item.Running) return false;
            item.Process.Dispose();
            return true;
        });
    }

    public void Dispose()
    {
        foreach (var item in programs) item.Process.Dispose();
        programs.Clear();
    }
}

internal sealed partial class MainWindow
{
    private readonly ActionButton stopProfile = new("Profil beenden", "\uE71A", ButtonStyle.Danger)
        { BackColor = Ui.Bar, Enabled = false };
    private readonly List<ProfileRun> runs = [];
    internal IReadOnlyList<ProfileRun> ActiveRuns => runs;
    private int runNumber;
    private bool stopping;

    private void RefreshRuns()
    {
        foreach (var run in runs) run.RemoveExited();
        runs.RemoveAll(run => run.Programs.Count == 0);
        stopProfile.Enabled = runs.Count > 0 && launching == null && !stopping;
    }

    private async Task ChooseRunToStop()
    {
        if (stopping || launching != null) return;
        RefreshRuns();
        if (runs.Count == 0) { Notify("Keine direkt gestarteten Profilprogramme aktiv."); return; }
        stopping = true;
        profiles.Enabled = stopProfile.Enabled = false;
        try
        {
            using var dialog = DialogWindow("Profil beenden", 480, 368);
            var choice = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Profilstart",
                Bounds = new Rectangle(D(18), D(16), D(444), D(30))
            };
            var hint = new Label
            {
                Text = "Nur die angehakten Programme dieses Starts schließen.",
                Bounds = new Rectangle(D(18), D(58), D(444), D(42))
            };
            var list = new CheckedListBox
            {
                AccessibleName = "Zu schließende Programme", CheckOnClick = true,
                BackColor = Ui.Card, ForeColor = Ui.Ink, HorizontalScrollbar = true,
                Bounds = new Rectangle(D(18), D(100), D(444), D(202))
            };
            choice.SelectedIndexChanged += (_, _) =>
            {
                list.Items.Clear();
                if (choice.SelectedItem is ProfileRun run)
                    foreach (var item in run.Programs) list.Items.Add(item, true);
            };
            foreach (var run in runs) choice.Items.Add(run);
            choice.SelectedIndex = 0;
            dialog.Controls.AddRange([choice, hint, list]);
            DialogButtons(dialog, 480, 368);
            var close = (ActionButton)dialog.AcceptButton!;
            close.Text = "Beenden";
            close.Kind = ButtonStyle.Danger;
            dialog.AcceptButton = null;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            var selected = list.CheckedItems.Cast<ProfileRun.ProgramInstance>().ToArray();
            foreach (var item in selected)
            {
                if (IsDisposed) return;
                Notify($"Schließe {item.Title} …");
                await item.CloseAsync(p => !IsDisposed && MessageBox.Show(this,
                    $"„{p.Title}“ ist noch aktiv. Beenden erzwingen? Ungespeicherte Daten können verloren gehen.",
                    "Programm beenden", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes);
            }
            if (IsDisposed) return;
            int remaining = selected.Count(item => item.Running);
            Notify($"{selected.Length - remaining} beendet · {remaining} noch aktiv.");
            watcher.Signal();
        }
        finally
        {
            stopping = false;
            if (!IsDisposed) { profiles.Enabled = true; RefreshRuns(); }
        }
    }
}
