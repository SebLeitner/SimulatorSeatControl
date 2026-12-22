using System.Diagnostics;
using System.Runtime.InteropServices;
using SeatControl;

internal static class Program
{
    private static int passed;

    [STAThread]
    static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args is ["--probe"])
        {
            Probe();
            return;
        }

        string root = Directory.CreateTempSubdirectory("Seat Tests ").FullName;
        string folder = Path.Combine(root, "Tools");
        string probe = Path.Combine(AppContext.BaseDirectory, $"Probe{Environment.ProcessId}.exe");
        try
        {
            File.Copy(Environment.ProcessPath!, probe);
            TestLinks(folder, probe);
            TestWindow(root, folder, probe);
            TestDashboard(folder);
            Console.WriteLine($"{passed} checks passed.");
        }
        finally
        {
            File.Delete(probe);
            Directory.Delete(root, true);
        }
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception($"FAILED: {name}");
        Console.WriteLine($"PASS: {name}");
        passed++;
    }

    private static void Link(string path, string target, string workingDirectory, string arguments = "")
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        dynamic link = shell.CreateShortcut(path);
        try
        {
            link.TargetPath = target;
            link.Arguments = arguments;
            link.WorkingDirectory = workingDirectory;
            link.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void TestLinks(string folder, string exe)
    {
        var list = new Shortcuts(folder);
        Check(list.Read().Length == 0 && Directory.Exists(folder), "first run creates Tools");
        File.WriteAllText(Path.Combine(folder, "ignored.exe"), "");
        File.WriteAllText(Path.Combine(folder, "ignored.lnk.txt"), "");
        Directory.CreateDirectory(Path.Combine(folder, "nested"));
        File.WriteAllText(Path.Combine(folder, "nested", "ignored.lnk"), "");
        Check(list.Read().Length == 0, "only top-level .lnk and .url");
        string link = Path.Combine(folder, "A Test.lnk");
        Link(link, exe, folder);
        var tool = list.Read().Single();
        Check(tool.Watch == exe && tool.Target == exe && tool.Name == "A Test", "resolve a shell shortcut");
        Check(new Processes([tool]).Inspect(tool).Phase == Phase.Ready, "stopped executable is ready");
        var gate = new PendingStarts();
        gate.Add(tool, 200);
        Check(gate.Merge(tool with { Link = "other" }, new(Phase.Ready), 300).Phase == Phase.Starting,
            "suppress rapid double launch across shortcuts");
        Check(gate.Merge(tool, new(Phase.Ready), 12300).CanStart, "start timeout releases action");
        gate.Add(tool, 200);
        var background = gate.Merge(tool, new(Phase.Running, 12), 400);
        Check(!background.CanStart && !background.CanFocus && background.Action == "Fokus",
            "background-only tool cannot be launched twice");

        var web = Path.Combine(folder, "B Web.URL");
        File.WriteAllText(web, "[InternetShortcut]\r\nURL=https://example.org/flight");
        var game = Path.Combine(folder, "C Steam.url");
        File.WriteAllText(game, "[InternetShortcut]\nURL=steam://rungameid/1250410");
        var entries = list.Read();
        Check(entries.Length == 3 && entries[1].Caption == "example.org" && entries[2].IsUrl
            && entries[2].Target != null, "sorted, web and Steam links parsed");
        Check(new Processes(entries).Inspect(entries[1]).Phase == Phase.Unknown, "no invented browser status");
        Shortcuts.SetOverride(game, exe);
        Check(list.Read()[2].Watch == exe && list.Read()[2].HasOverride, "custom process mapping");
        Shortcuts.SetOverride(game, null);
        Check(list.Read()[2].Watch == null && !list.Read()[2].HasOverride, "remove process mapping");
        File.WriteAllText(web, "URL=file:///C:/Windows/cmd.exe");
        File.WriteAllText(game, "URL=steam://uninstall/42");
        Check(list.Read().Skip(1).All(t => t.Error != null), "unsupported URLs disabled on change");
        string bad = Path.Combine(folder, "Z Broken.lnk");
        File.WriteAllText(bad, "not a link");
        entries = list.Read();
        Check(entries[0].Error == null && entries[^1].Error != null, "corrupt link isolated");
        File.Delete(link);
        Link(link, Path.Combine(folder, "missing.exe"), folder);
        tool = list.Read(true)[0];
        Check(new Processes([tool]).Inspect(tool).Phase == Phase.Broken, "missing executable disabled");
        foreach (var t in list.Read()) File.Delete(t.Link);
        Check(list.Read().Length == 0, "removed links disappear");
    }

    private static void Probe()
    {
        using var form = new Form { Text = "SeatControl test", WindowState = FormWindowState.Minimized };
        using var timer = new System.Windows.Forms.Timer { Interval = 30000 };
        timer.Tick += (_, _) => form.Close();
        form.Shown += (_, _) =>
        {
            File.WriteAllText("ready.txt", Environment.ProcessId.ToString());
            timer.Start();
        };
        Application.Run(form);
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    private static bool Wait(Func<bool> done)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            if (done()) return true;
            Thread.Sleep(60);
        } while (sw.Elapsed < TimeSpan.FromSeconds(10));
        return false;
    }

    private static void TestWindow(string root, string folder, string probe)
    {
        string path = Path.Combine(folder, "Fenster prüfen.lnk");
        Link(path, probe, root, "--probe");
        var tool = new Shortcuts(folder).Read().Single();
        using var dashboard = new MainWindow(folder);
        dashboard.Show();
        var grid = dashboard.Controls.OfType<Panel>().Single();
        Button? Action() => grid.Controls.OfType<ToolCard>().SingleOrDefault()?.Controls
            .OfType<Button>().Single(b => b.Text != "");
        Check(Wait(() => Action() is { Text: "Starten", Enabled: true }), "initial start button");
        Action()!.PerformClick();
        Check(!Action()!.Enabled, "start button locks immediately");
        var marker = Path.Combine(root, "ready.txt");
        Check(Wait(() => File.Exists(marker) && new FileInfo(marker).Length > 0),
            "real .lnk starts program with arguments and working directory");
        using var child = Process.GetProcessById(int.Parse(File.ReadAllText(marker)));
        try
        {
            Check(Wait(() => Action() is { Text: "Fokus", Enabled: true }), "running switches to Fokus");
            var external = new Processes([tool]).Inspect(tool);
            Check(external.CanFocus && external.Pid == child.Id && IsIconic(external.Window),
                "independent scan finds minimized window by full EXE path");
            string duplicate = Path.Combine(root, Path.GetFileName(probe));
            File.Copy(probe, duplicate);
            var other = tool with { Watch = duplicate, Target = duplicate };
            Check(new Processes([other]).Inspect(other).Phase == Phase.Ready,
                "same EXE name in another folder does not match");
            string steam = Path.Combine(root, "Simulator.url");
            File.WriteAllText(steam, "URL=steam://rungameid/1250410");
            Shortcuts.SetOverride(steam, probe);
            var launcher = new Shortcuts(root).Read().Single(t => t.IsUrl);
            Check(new Processes([launcher]).Inspect(launcher).Window == external.Window,
                "launcher mapping finds the running application window");
            File.Delete(steam);
            dashboard.Activate();
            Action()!.PerformClick();
            Check(Wait(() => !IsIconic(external.Window)), "Fokus restores the minimized window");
            Check(Wait(() => GetForegroundWindow() == external.Window), "Fokus brings window to foreground");
            Check(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(probe)).Length == 1,
                "Fokus did not start a second instance");
            child.CloseMainWindow();
            Check(Wait(() => child.HasExited && Action() is { Text: "Starten", Enabled: true }),
                "external exit restores Starten");
            File.Delete(path);
            Check(Wait(() => Action() == null), "dashboard detects removal without restart");
        }
        finally
        {
            if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
            dashboard.Close();
        }
    }

    private static void TestDashboard(string folder)
    {
        Directory.CreateDirectory("TestResults");
        using var form = new MainWindow(folder, monitor: false);
        form.Show();
        form.Render([]);
        void Capture(string name)
        {
            Application.DoEvents();
            using var image = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
            image.Save($"TestResults/{name}.png", System.Drawing.Imaging.ImageFormat.Png);
        }
        Capture("Leer");
        Entry Example(string name, string exe, Phase phase) =>
            new(new Tool(Path.Combine(folder, name + ".lnk"), exe, exe),
                new State(phase, 1, phase == Phase.Running ? 1 : 0));
        Entry[] examples = [
            Example("Audio Mixer", "Mixer.exe", Phase.Running),
            Example("Charts", "Charts.exe", Phase.Ready),
            Example("Checklist", "Checklist.exe", Phase.Ready),
            Example("Flight Tracker", "Tracker.exe", Phase.Running),
            Example("Flugplanung", "FlightPlan.exe", Phase.Ready),
            Example("Ground Services", "Ground.exe", Phase.Ready),
            Example("Radio Panel", "Radio.exe", Phase.Running),
            Example("Traffic", "Traffic.exe", Phase.Ready),
            new(new Tool(Path.Combine(folder, "Wetterkarte.url"), "https://wetter.example", null), new(Phase.Unknown))
        ];
        form.Render(examples);
        Capture("Beispiel");
        var grid = form.Controls.OfType<Panel>().Single();
        int Count() => grid.Controls.OfType<ToolCard>().Count(c => c.Visible);
        Check(Count() == 9, "nine dashboard cards");
        var search = form.Controls.OfType<TextBox>().Single();
        search.Text = "RADIO";
        Check(Count() == 1, "case-insensitive search");
        search.Clear();
        form.Controls.OfType<Button>().Single(b => b.Text.StartsWith("Läuft")).PerformClick();
        Check(Count() == 3, "running filter");
        form.Controls.OfType<Button>().Single(b => b.Text.StartsWith("Alle")).PerformClick();
        form.ClientSize = new Size(740, 540);
        Capture("Kompakt");
        Check(grid.VerticalScroll.Visible && !grid.HorizontalScroll.Visible,
            "narrow layout scrolls vertically only");
        grid.AutoScrollPosition = new Point(0, 1000);
        search.Text = "traffic";
        Check(Count() == 1 && grid.AutoScrollPosition.Y == 0 && !grid.VerticalScroll.Visible,
            "search resets scroll position");
        search.Clear();
        Check(Count() == 9 && grid.VerticalScroll.Visible, "all cards return after clearing search");
        form.Close();
    }
}
