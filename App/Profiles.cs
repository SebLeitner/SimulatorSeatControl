namespace SeatControl;

internal sealed record StartStep(string Key, int Delay, bool Wait, bool Confirm = false);
internal sealed record StartProfile(string Name, List<StartStep> Steps);

internal sealed partial class MainWindow
{
    private void ProfileMenu()
    {
        profileMenu.Items.Clear();
        if (runs.Count > 0)
        {
            profileMenu.Items.Add("Profil beenden …", null, async (_, _) => await ChooseRunToStop());
            profileMenu.Items.Add(new ToolStripSeparator());
        }
        foreach (var profile in settings.Profiles)
        {
            var item = new ToolStripMenuItem(profile.Name.Replace("&", "&&"));
            item.DropDownItems.Add("Starten", null, async (_, _) => await RunProfile(profile));
            item.DropDownItems.Add("Bearbeiten …", null, (_, _) => EditProfile(profile));
            item.DropDownItems.Add("Löschen", null, (_, _) =>
            {
                if (MessageBox.Show(this, $"Profil „{profile.Name}“ löschen?", Text, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes) return;
                settings.Profiles.Remove(profile);
                SaveLayout();
            });
            profileMenu.Items.Add(item);
        }
        if (settings.Profiles.Count > 0) profileMenu.Items.Add(new ToolStripSeparator());
        profileMenu.Items.Add("Neues Startprofil …", null, (_, _) => EditProfile(null));
        profileMenu.Show(profiles, new Point(0, profiles.Height));
    }

    private void EditProfile(StartProfile? original)
    {
        using var form = DialogWindow("Startprofil bearbeiten", 660, 464);
        var name = new TextBox { Text = original?.Name ?? "Cockpit", BackColor = Ui.Card, ForeColor = Ui.Ink,
            Bounds = new Rectangle(D(18), D(17), D(624), D(30)), AccessibleName = "Profilname" };
        var table = new DataGridView
        {
            Bounds = new Rectangle(D(18), D(58), D(624), D(280)),
            BackgroundColor = Ui.Canvas, ForeColor = Ui.Ink,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            EnableHeadersVisualStyles = false, GridColor = Ui.Edge, BorderStyle = BorderStyle.None,
            EditMode = DataGridViewEditMode.EditOnEnter
        };
        table.DefaultCellStyle.BackColor = Ui.Card;
        table.DefaultCellStyle.ForeColor = Ui.Ink;
        table.DefaultCellStyle.SelectionBackColor = Ui.Hover;
        table.DefaultCellStyle.SelectionForeColor = Ui.Blue;
        table.ColumnHeadersDefaultCellStyle.BackColor = Ui.Bar;
        table.ColumnHeadersDefaultCellStyle.ForeColor = Ui.Ink;
        table.RowTemplate.Height = D(30);
        table.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Start", FillWeight = 55 });
        table.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Verknüpfung", ReadOnly = true, FillWeight = 300 });
        table.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Pause davor (s)", FillWeight = 115 });
        table.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Auf Prozess warten", FillWeight = 132 });
        table.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Manuell bestätigen", FillWeight = 130 });
        foreach (DataGridViewColumn col in table.Columns) col.SortMode = DataGridViewColumnSortMode.NotSortable;
        var available = cards.ToDictionary(c => Key(c.Entry.Tool), StringComparer.OrdinalIgnoreCase);
        var rows = (original?.Steps.Select(s => s.Key) ?? Enumerable.Empty<string>())
            .Concat(available.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string key in rows)
        {
            var step = original?.Steps.FirstOrDefault(s => string.Equals(s.Key,key,StringComparison.OrdinalIgnoreCase));
            var card = available.GetValueOrDefault(key);
            int i = table.Rows.Add(step != null, card == null ? "Fehlt · " + key : $"{card.Title}   ·   {card.Entry.Tool.Kind switch
                { Shelf.Firefox => "Firefox", Shelf.Folders => "Ordner", _ => "Programm" }}",
                (step?.Delay ?? 0).ToString(), step?.Wait ?? false, step?.Confirm ?? false);
            var row = table.Rows[i];
            row.Tag = key;
            row.Cells[1].ToolTipText = key;
            row.Cells[3].ReadOnly = card?.Entry.Tool.Watch == null;
        }
        void MoveRow(int direction)
        {
            table.EndEdit();
            if (table.CurrentRow is not DataGridViewRow row) return;
            int dest = row.Index + direction;
            if (dest < 0 || dest >= table.Rows.Count) return;
            table.Rows.Remove(row);
            table.Rows.Insert(dest, row);
            table.CurrentCell = row.Cells[1];
        }
        var up = new ActionButton("Hoch") { Bounds = new Rectangle(D(18), D(350), D(85), D(34)) };
        var down = new ActionButton("Runter") { Bounds = new Rectangle(D(110), D(350), D(85), D(34)) };
        up.Click += (_, _) => MoveRow(-1);
        down.Click += (_, _) => MoveRow(1);
        var hint = new Label { Text = "Markierte Einträge starten von oben nach unten.\nManuell bestätigen pausiert nach dem Start.",
            Bounds = new Rectangle(D(210), D(346), D(432), D(64)), ForeColor = Ui.Muted };
        form.Controls.AddRange([name,table,up,down,hint]);
        DialogButtons(form,660,464);
        while (form.ShowDialog(this) == DialogResult.OK)
        {
            table.EndEdit();
            try
            {
                string title = name.Text.Trim();
                if (title.Length == 0 || settings.Profiles.Any(p => p != original && p.Name.Equals(title, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("Bitte einen eindeutigen Profilnamen eingeben.");
                List<StartStep> steps = [];
                foreach (DataGridViewRow row in table.Rows)
                {
                    if (row.Cells[0].Value is not true) continue;
                    if (!int.TryParse(row.Cells[2].Value?.ToString(), out int delay) || delay is < 0 or > 600)
                        throw new ArgumentException("Pause in ganzen Sekunden von 0 bis 600 angeben.");
                    steps.Add(new StartStep((string)row.Tag!, delay, row.Cells[3].Value is true, row.Cells[4].Value is true));
                }
                if (steps.Count == 0) throw new ArgumentException("Mindestens einen Eintrag unter Start anhaken.");
                var result = new StartProfile(title, steps);
                if (original == null) settings.Profiles.Add(result);
                else settings.Profiles[settings.Profiles.IndexOf(original)] = result;
                SaveLayout();
                Notify($"Profil „{title}“ gespeichert.");
                return;
            }
            catch (ArgumentException e) { Error(e); }
        }
    }

    private bool ConfirmStep(string title)
    {
        using var prompt = DialogWindow("Startprofil fortsetzen", 460, 162);
        prompt.Controls.Add(new Label
        {
            Text = $"Ist „{title}“ bereit?", UseMnemonic = false, AutoEllipsis = true,
            Bounds = new Rectangle(D(18), D(18), D(424), D(80))
        });
        DialogButtons(prompt, 460, 162);
        ((Button)prompt.AcceptButton!).Text = "Weiter";
        return prompt.ShowDialog(this) == DialogResult.OK;
    }

    internal Task RunProfile(StartProfile profile) => RunProfile(profile, ConfirmStep);

    internal async Task RunProfile(StartProfile profile, Func<string, bool> confirm)
    {
        if (launching != null || stopping) return;
        using var cancel = new CancellationTokenSource();
        launching = cancel;
        stopProfile.Enabled = false;
        var run = new ProfileRun(profile.Name, ++runNumber);
        profiles.Text = "Abbrechen";
        var token = cancel.Token;
        int done = 0, skipped = 0;
        try
        {
            foreach (var step in profile.Steps)
            {
                token.ThrowIfCancellationRequested();
                profiles.Text = $"Stopp  {done + 1}/{profile.Steps.Count}";
                var card = cards.FirstOrDefault(c => Key(c.Entry.Tool).Equals(step.Key, StringComparison.OrdinalIgnoreCase))
                    ?? throw new IOException("Verknüpfung fehlt: " + step.Key);
                var tool = card.Entry.Tool;
                if (step.Wait && tool.Watch == null) throw new IOException("Prozess zuordnen: " + tool.Name);
                Notify($"{profile.Name} · {card.Title}");
                await Task.Delay(TimeSpan.FromSeconds(step.Delay), token);
                var status = pending.Merge(tool, new Processes([tool]).Inspect(tool), Environment.TickCount64);
                if (status.CanStart)
                {
                    run.Launch(tool, card.Title);
                    if (tool.Kind == Shelf.Programs) pending.Add(tool, Environment.TickCount64);
                    watcher.Signal();
                }
                else if (status.Phase == Phase.Broken) throw new IOException(status.Hint);
                else skipped++;
                if (step.Wait)
                {
                    long end = Environment.TickCount64 + 120000;
                    while (new Processes([tool]).Inspect(tool).Phase != Phase.Running)
                    {
                        if (Environment.TickCount64 > end) throw new TimeoutException(tool.Name + " nach 120 s nicht erkannt.");
                        await Task.Delay(750, token);
                    }
                }
                if (step.Confirm && !confirm(card.Title)) throw new OperationCanceledException();
                done++;
                await Task.Yield();
            }
            Notify($"{profile.Name} · {done-skipped} gestartet, {skipped} übersprungen.");
        }
        catch (OperationCanceledException) { if (!IsDisposed) Notify("Profilstart abgebrochen."); }
        catch (Exception e) { if (!IsDisposed) Error(e); }
        finally
        {
            launching = null;
            if (IsDisposed) run.Dispose();
            else
            {
                profiles.Text = "Startprofile";
                runs.Insert(0, run);
                RefreshRuns();
            }
        }
    }
}
