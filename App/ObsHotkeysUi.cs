namespace SeatControl;

internal sealed partial class MainWindow
{
    private readonly ActionButton obsButton = new("OBS");
    private JoystickInput? joystick;
    private ObsHotkeyDialog? obsDialog;
    private bool obsBusy, obsDisposed, obsEditing, obsClosing, obsCloseReady;
    private ObsHoldController? obsHold;
    private Task<bool>? obsHoldStopping;
    private CancellationTokenSource? obsOperation;
    private string obsStatus = "Noch keine OBS-Aktion ausgeführt.";

    private void InitObsHotkeys(bool monitor)
    {
        obsButton.BackColor = Ui.Bar;
        obsButton.AccessibleName = "OBS Joystick-Hotkeys";
        obsButton.Click += async (_, _) => await EditObsHotkeysAsync();
        Controls.Add(obsButton);
        RefreshObsButton();
        if (monitor) Shown += (_, _) => { RefreshJoystick(); StartObsHold(); };
        FormClosing += async (_, e) =>
        {
            if (obsCloseReady || (obsHold == null && obsHoldStopping?.IsCompleted != false)) return;
            e.Cancel = true;
            if (obsClosing) return;
            obsClosing = true;
            obsButton.Enabled = false;
            await Task.Yield(); // Do not call Close recursively inside the original FormClosing event.
            bool muted = await StopObsHoldAsync();
            if (IsDisposed || Disposing) return;
            if (!muted && e.CloseReason == CloseReason.UserClosing)
                MessageBox.Show(this, "OBS hat die Stummschaltung nicht bestätigt. Bitte die PTT-Quelle in OBS stummschalten.",
                    "OBS Push-to-Talk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            obsCloseReady = true;
            Close();
        };
    }

    private void RefreshObsButton()
    {
        obsButton.Kind = settings.Obs.Enabled && joystick != null ? ButtonStyle.Focus : ButtonStyle.Normal;
        tips.SetToolTip(obsButton, $"OBS Joystick-Hotkeys · {settings.Obs.Bindings.Count} Zuordnung(en)\n" +
            (settings.Obs.Enabled ? "Aktiv" : "Inaktiv") + "\n" + obsStatus);
        obsButton.Invalidate();
    }

    private bool RefreshJoystick()
    {
        if (obsDisposed) return false;
        if (!settings.Obs.Enabled && obsDialog == null)
        {
            joystick?.Dispose();
            joystick = null;
        }
        else if (joystick == null)
        {
            try { joystick = new JoystickInput(OnJoystickButton); }
            catch (Exception e)
            {
                obsStatus = e.Message;
                Notify(obsStatus);
            }
        }
        RefreshObsButton();
        return joystick != null;
    }

    private void StartObsHold()
    {
        if (obsDisposed || obsClosing || !settings.Obs.Enabled || obsHold != null) return;
        var config = settings.Obs;
        if (!config.Bindings.Any(b => b.Action == ObsAction.PushToTalk)) return;
        obsHold = new ObsHoldController(config.Bindings,
            async token => await ObsConnection.OpenAsync(config.Port,
                ObsPassword.Unprotect(config.PasswordProtected), token).ConfigureAwait(false), PublishHoldStatus);
    }

    private void PublishHoldStatus(string message)
    {
        if (obsDisposed || !IsHandleCreated || IsDisposed) return;
        try
        {
            BeginInvoke(() =>
            {
                if (obsDisposed || obsEditing || obsClosing || Disposing || IsDisposed) return;
                obsStatus = message;
                Notify(obsStatus);
                RefreshObsButton();
            });
        }
        catch (InvalidOperationException) { /* Window closing */ }
    }

    private Task<bool> StopObsHoldAsync()
    {
        if (obsHold != null)
        {
            obsHoldStopping = obsHold.StopAsync();
            obsHold = null;
        }
        return obsHoldStopping ?? Task.FromResult(true);
    }

    private async Task EditObsHotkeysAsync()
    {
        if (obsEditing || obsClosing) return;
        obsEditing = true;
        obsButton.Enabled = false;
        try
        {
            // Editing or disabling a PTT mapping must release every currently open source.
            bool muted = await StopObsHoldAsync();
            if (obsDisposed || obsClosing || IsDisposed) return;
            if (!muted)
                MessageBox.Show(this, "OBS hat die Stummschaltung nicht bestätigt. Prüfe den Zustand der PTT-Quelle in OBS.",
                    "OBS Push-to-Talk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            obsHoldStopping = null;
            using var dialog = new ObsHotkeyDialog(settings.Obs, obsStatus);
            obsDialog = dialog;
            dialog.SetInputAvailable(RefreshJoystick());
            if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result != null)
            {
                settings.Obs = dialog.Result;
                SaveLayout();
                obsStatus = settings.Obs.Enabled ? "Hotkeys aktiv. Warte auf Joystick-Taste." : "Hotkeys deaktiviert.";
                Notify(obsStatus);
            }
        }
        finally
        {
            obsDialog = null;
            obsEditing = false;
            if (!obsDisposed && !obsClosing && !IsDisposed)
            {
                obsButton.Enabled = true;
                RefreshJoystick();
                StartObsHold();
            }
        }
    }

    private async void OnJoystickButton(JoystickButton button, bool pressed)
    {
        if (obsDisposed || obsClosing) return;
        if (obsDialog != null) { if (pressed) obsDialog.Learned(button); return; }
        if (obsEditing || !settings.Obs.Enabled) return;
        var binding = settings.Obs.Bindings.FirstOrDefault(b => b.Button.Matches(button));
        if (binding == null) return;
        if (binding.Action == ObsAction.PushToTalk)
        {
            obsHold?.ButtonChanged(button, pressed);
            return;
        }
        if (!pressed || obsBusy) return;

        obsBusy = true;
        using var operation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        obsOperation = operation;
        try
        {
            using var obs = await ObsConnection.OpenAsync(settings.Obs.Port,
                ObsPassword.Unprotect(settings.Obs.PasswordProtected), operation.Token);
            bool muted = await obs.ExecuteAsync(binding, operation.Token);
            obsStatus = $"{binding.Source}: {(muted ? "stumm" : "Ton an")}.";
        }
        catch (OperationCanceledException) { obsStatus = "OBS-Zeitüberschreitung. Zustand in OBS prüfen."; }
        catch (Exception e) { obsStatus = "OBS: " + e.Message; }
        finally
        {
            obsOperation = null;
            obsBusy = false;
            if (!obsDisposed && !IsDisposed && !Disposing)
            {
                Notify(obsStatus);
                RefreshObsButton();
            }
        }
    }

    private void DisposeObsHotkeys()
    {
        obsDisposed = true;
        obsOperation?.Cancel();
        _ = StopObsHoldAsync(); // Normal window closing awaits this above; disposal is a best-effort fallback.
        joystick?.Dispose();
        joystick = null;
    }
}

internal sealed class ObsHotkeyDialog : Form
{
    private readonly CheckBox enabled = new() { Text = "Joystick-Hotkeys aktivieren", AutoSize = true };
    private readonly NumericUpDown port = new() { Minimum = 1, Maximum = 65535, Value = 4455 };
    private readonly TextBox password = new() { UseSystemPasswordChar = true };
    private readonly ComboBox source = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox action = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ListBox mappings = new() { IntegralHeight = false, HorizontalScrollbar = true };
    private readonly Label learned = new() { AutoEllipsis = true };
    private readonly Label status = new() { AutoEllipsis = true, ForeColor = Ui.Muted };
    private readonly ActionButton load = new("Quellen laden");
    private readonly ActionButton learn = new("Taste lernen");
    private readonly ActionButton add = new("Hinzufügen");
    private readonly ActionButton replace = new("Ersetzen");
    private readonly ActionButton remove = new("Löschen");
    private readonly ActionButton save = new("Speichern", kind: ButtonStyle.Primary);
    private readonly List<ObsBinding> bindings;
    private readonly CancellationTokenSource lifetime = new();
    private JoystickButton? captured;
    private bool learning, inputAvailable, closing, loading, sourcesLoaded, disposed;
    public ObsSettings? Result { get; private set; }

    public ObsHotkeyDialog(ObsSettings settings, string lastStatus)
    {
        Text = "OBS · Joystick-Hotkeys";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(650, 540);
        BackColor = Ui.Canvas;
        ForeColor = Ui.Ink;
        Font = new Font("Segoe UI", 9);
        enabled.Checked = settings.Enabled;
        port.Value = settings.Port;
        bindings = settings.Bindings.ToList();
        status.Text = lastStatus;
        try { password.Text = ObsPassword.Unprotect(settings.PasswordProtected); }
        catch { status.Text = "Kennwort nicht lesbar. Bitte erneut eingeben."; }

        LabelAt("OBS WebSocket 5 · localhost", 18, 12, 610, 28);
        LabelAt("Port", 18, 49, 80, 24);
        LabelAt("Kennwort", 155, 49, 260, 24);
        Place(port, 18, 73, 110, 29);
        Place(password, 155, 73, 296, 29);
        Place(load, 465, 70, 167, 34);
        LabelAt("Audioquelle in OBS", 18, 125, 412, 24);
        LabelAt("Aktion", 465, 125, 167, 24);
        Place(source, 18, 149, 433, 30);
        Place(action, 465, 149, 167, 30);
        action.Items.AddRange(Enum.GetValues<ObsAction>().Select(a => (object)ObsBinding.Caption(a)).ToArray());
        action.SelectedIndex = (int)ObsAction.PushToTalk;
        Place(learn, 18, 192, 140, 34);
        Place(learned, 171, 192, 461, 34);
        learned.Text = "Noch keine Taste gewählt";
        LabelAt("Halten (PTT): drücken = Ton an, loslassen = stumm. Lernmodus ggf. zweimal drücken.", 18, 232, 614, 22);
        Place(add, 18, 260, 140, 34);
        Place(replace, 168, 260, 140, 34);
        Place(remove, 492, 260, 140, 34);
        Place(mappings, 18, 302, 614, 125);
        Place(enabled, 18, 437, 300, 25);
        Place(status, 18, 465, 614, 25);
        var cancel = new ActionButton("Abbrechen") { DialogResult = DialogResult.Cancel };
        Place(cancel, 382, 495, 120, 34);
        Place(save, 512, 495, 120, 34);
        CancelButton = cancel;

        load.Click += async (_, _) => await LoadSources();
        learn.Click += (_, _) =>
        {
            learning = !learning;
            if (learning) { captured = null; learned.Text = "Joystick-Taste jetzt drücken …"; }
            else learned.Text = "Lernen abgebrochen";
            learn.Text = learning ? "Lernen beenden" : "Taste lernen";
            RefreshButtons();
        };
        mappings.SelectedIndexChanged += (_, _) =>
        {
            if (mappings.SelectedIndex >= 0)
            {
                var binding = bindings[mappings.SelectedIndex];
                captured = binding.Button;
                learning = false;
                learn.Text = "Taste lernen";
                learned.Text = captured.Caption;
                action.SelectedIndex = (int)binding.Action;
                source.SelectedItem = binding.Source;
            }
            RefreshButtons();
        };
        source.SelectedIndexChanged += (_, _) => RefreshButtons();
        port.ValueChanged += (_, _) => InvalidateSources();
        password.TextChanged += (_, _) => InvalidateSources();
        add.Click += (_, _) => UpdateBinding(false);
        replace.Click += (_, _) => UpdateBinding(true);
        remove.Click += (_, _) =>
        {
            if (mappings.SelectedIndex < 0) return;
            bindings.RemoveAt(mappings.SelectedIndex);
            RefreshMappings();
        };
        save.Click += (_, _) => Save();
        Shown += (_, _) => RefreshButtons();
        FormClosing += (_, _) => { closing = true; lifetime.Cancel(); };
        RefreshMappings();
    }

    private void LabelAt(string text, int x, int y, int w, int h) =>
        Place(new Label { Text = text, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft }, x, y, w, h);

    private void Place(Control c, int x, int y, int w, int h)
    {
        c.SetBounds(x, y, w, h);
        if (c is ActionButton) c.BackColor = Ui.Canvas;
        else if (c is TextBox or NumericUpDown or ComboBox or ListBox)
        { c.BackColor = Ui.Card; c.ForeColor = Ui.Ink; }
        Controls.Add(c);
    }

    public void SetInputAvailable(bool available)
    {
        inputAvailable = available;
        if (!available) status.Text = "Joystick-Eingabe konnte nicht gestartet werden.";
        RefreshButtons();
    }

    public void Learned(JoystickButton button)
    {
        if (!learning || closing) return;
        captured = button;
        learning = false;
        learned.Text = button.Caption;
        learn.Text = "Taste lernen";
        RefreshButtons();
    }

    private void InvalidateSources()
    {
        sourcesLoaded = false;
        source.Items.Clear();
        RefreshButtons();
    }

    private async Task LoadSources()
    {
        loading = true;
        sourcesLoaded = false;
        RefreshButtons();
        status.Text = "Verbinde mit OBS …";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            // Disable changes while reading so the result always belongs to these credentials.
            using var connection = await ObsConnection.OpenAsync((int)port.Value, password.Text, timeout.Token);
            var names = await connection.AudioSourcesAsync(timeout.Token);
            if (closing) return;
            string? old = source.SelectedItem as string;
            source.Items.Clear();
            source.Items.AddRange(names.Cast<object>().ToArray());
            if (mappings.SelectedIndex >= 0) old = bindings[mappings.SelectedIndex].Source;
            if (old != null && names.Contains(old)) source.SelectedItem = old;
            else if (names.Length > 0) source.SelectedIndex = 0;
            sourcesLoaded = true;
            status.Text = names.Length > 0 ? $"Verbunden · {names.Length} Audioquelle(n)" : "Verbunden, aber keine Audioquelle gefunden.";
        }
        catch (OperationCanceledException) { if (!closing) status.Text = "OBS-Zeitüberschreitung. Server und Port prüfen."; }
        catch (Exception e) { if (!closing) status.Text = "OBS: " + e.Message; }
        finally { loading = false; if (!closing) RefreshButtons(); }
    }

    private void RefreshButtons()
    {
        load.Enabled = !loading;
        port.Enabled = password.Enabled = !loading;
        learn.Enabled = inputAvailable;
        bool valid = captured != null && source.SelectedItem is string && sourcesLoaded && !learning && !loading;
        add.Enabled = valid;
        replace.Enabled = valid && mappings.SelectedIndex >= 0;
        remove.Enabled = mappings.SelectedIndex >= 0;
        save.Enabled = !loading;
    }

    private void RefreshMappings()
    {
        mappings.Items.Clear();
        mappings.Items.AddRange(bindings.Cast<object>().ToArray());
        RefreshButtons();
    }

    private void UpdateBinding(bool replacing)
    {
        if (captured == null || source.SelectedItem is not string selected || !sourcesLoaded) return;
        int index = replacing ? mappings.SelectedIndex : -1;
        if (bindings.Where((_, i) => i != index).Any(b => b.Button.Matches(captured)))
        {
            status.Text = "Diese Taste ist bereits belegt. Wähle die vorhandene Zuordnung und „Ersetzen“.";
            return;
        }
        var binding = new ObsBinding(captured, selected, (ObsAction)action.SelectedIndex);
        if (bindings.Where((_, i) => i != index).Any(b => ObsSettings.Conflicts(b, binding)))
        {
            status.Text = "PTT und andere Aktionen dürfen dieselbe OBS-Quelle nicht gemeinsam steuern.";
            return;
        }
        if (index >= 0) bindings[index] = binding;
        else { index = bindings.Count; bindings.Add(binding); }
        RefreshMappings();
        mappings.SelectedIndex = index;
        status.Text = "Zuordnung bereit. Speichern übernimmt die Änderungen.";
    }

    private void Save()
    {
        if (enabled.Checked && bindings.Count == 0)
        {
            status.Text = "Erstelle zuerst eine Zuordnung (Taste lernen → Hinzufügen).";
            return;
        }
        try
        {
            Result = new ObsSettings { Enabled = enabled.Checked, Port = (int)port.Value,
                PasswordProtected = ObsPassword.Protect(password.Text), Bindings = bindings.ToList() };
            DialogResult = DialogResult.OK;
        }
        catch (Exception e) { status.Text = e.Message; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            closing = true;
            lifetime.Cancel();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
