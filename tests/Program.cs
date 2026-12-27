using System.Diagnostics;
using System.Runtime.InteropServices;
using SeatControl;

internal static class Program
{
    private static int passed;
    private static volatile string lastPassed = "none";
    private static readonly bool CI = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    [STAThread]
    static void Main(string[] args)
    {
        // An exception inside a window callback must not open WinForms' modal error dialog.
        Application.ThreadException += (_, e) =>
        {
            Console.Error.WriteLine(e.Exception);
            if (CI) Report(e.Exception);
            Environment.Exit(1);
        };
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args is ["--probe"])
        {
            Probe();
            return;
        }

        // Surface a stalled UI test before the runner drops all diagnostics at the job timeout.
        using var watchdog = CI ? new System.Threading.Timer(_ =>
        {
            Console.WriteLine($"::error::Windows tests timed out. Last passed: {lastPassed}");
            Environment.Exit(1);
        }, null, TimeSpan.FromSeconds(60), Timeout.InfiniteTimeSpan) : null;

        string root = Directory.CreateTempSubdirectory("Seat Tests ").FullName;
        string folder = Path.Combine(root, "Tools");
        string probe = Path.Combine(AppContext.BaseDirectory, $"Probe{Environment.ProcessId}.exe");
        try
        {
            File.Copy(Environment.ProcessPath!, probe);
            TestLibrary(root, probe);
            TestLinks(folder, probe);
            TestWindow(root, folder, probe);
            if (CI)
                Console.WriteLine("::notice::Window and profile tests passed");
            TestDashboard(folder);
            TestMonitorLock(folder);
            ObsTests.Run(folder, Check);
            if (CI)
                Console.WriteLine($"::notice::{passed} checks passed.");
            Console.WriteLine($"{passed} checks passed.");
        }
        catch (Exception ex) when (CI)
        {
            Report(ex);
            throw;
        }
        finally
        {
            File.Delete(probe);
            Directory.Delete(root, true);
        }
    }

    private static void Report(Exception ex)
    {
        string detail = ex.ToString().Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");
        Console.WriteLine($"::error::After {lastPassed} - {detail}");
    }

    private static void Check(bool success, string name)
    {
        if (!success)
        {
            if (CI)
                Console.WriteLine($"::error::FAILED: {name}");
            throw new Exception($"FAILED: {name}");
        }
        Console.WriteLine($"PASS: {name}");
        lastPassed = name;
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

    private static void TestLibrary(string root, string probe)
    {
        string library = Path.Combine(root, "Ablage");
        var catalog = new Shortcuts(library);
        catalog.Read();
        Check(LibraryLinks.Names.All(n => Directory.Exists(Path.Combine(library,n))), "typed folders created");
        string target = Directory.CreateDirectory(Path.Combine(root, "Meine Flüge")).FullName;
        File.WriteAllText(Path.Combine(target,"example.txt"),"untouched");
        Check(LibraryLinks.Import(library,target) == Shelf.Folders, "folder drop creates link");
        Check(LibraryLinks.Import(library,probe) == Shelf.Programs, "executable drop creates link");
        LibraryLinks.Bookmark(library,"Charts","https://example.org/a?x=1&z=2");
        var tools = catalog.Read();
        Check(tools.Length == 3 && tools.Single(t => t.Kind == Shelf.Folders).Target == target
            && tools.Single(t => t.Kind == Shelf.Programs).Watch == probe, "link types and targets");
        var web = tools.Single(t => t.Kind == Shelf.Firefox);
        var start = LibraryLinks.BrowserStart("firefox.exe", web.Target!);
        Check(!start.UseShellExecute && start.ArgumentList.SequenceEqual(new[]{"-new-tab","https://example.org/a?x=1&z=2"}),
            "Firefox receives one URL argument in a new tab");
        try { LibraryLinks.Bookmark(library,"Bad","file:///c:/bad.exe"); throw new Exception("URL accepted"); }
        catch (ArgumentException) { Check(true,"reject local file URLs"); }
        try { LibraryLinks.Bookmark(library,"Charts","https://example.org/b"); throw new Exception("duplicate"); }
        catch (IOException) { Check(true,"never overwrite existing bookmarks"); }
        var config = new DashboardSettings();
        config.Profiles.Add(new StartProfile("Flug", [new StartStep("a",1,true,true), new StartStep("b",2,false)]));
        config.Titles["a"]="Eigener Name";
        config.Icons["a"]="logo.ico";
        config.Save(library);
        var restored = DashboardSettings.Load(library);
        Check(restored.Titles["a"]=="Eigener Name" && restored.Icons["a"]=="logo.ico"
            && restored.Profiles.Single().Steps.SequenceEqual(config.Profiles.Single().Steps), "profile order, delays and customization saved");
    }

    private static void TestLinks(string folder, string exe)
    {
        var list = new Shortcuts(folder);
        Check(list.Read().Length == 0 && Directory.Exists(folder), "first run creates Tools");
        File.WriteAllText(Path.Combine(folder, "ignored.exe"), "");
        File.WriteAllText(Path.Combine(folder, "ignored.lnk.txt"), "");
        var category = Directory.CreateDirectory(Path.Combine(folder, "Funk")).FullName;
        var extra = Directory.CreateDirectory(Path.Combine(category, "nested")).FullName;
        var reserved = Directory.CreateDirectory(Path.Combine(folder, "Status")).FullName;
        File.WriteAllText(Path.Combine(extra, "ignored.lnk"), "");
        File.WriteAllText(Path.Combine(reserved, "ignored.url"), "");
        Check(list.Read().Length == 0, "only root and first-level categories, no Status");
        var nestedLink = Path.Combine(category, "Funk - Verknüpfung.lnk");
        Link(nestedLink, exe, folder);
        var nested = list.Read().Single();
        Check(nested.Name == "Funk" && nested.Link == nestedLink, "clean display title preserves link");
        Shortcuts.SetOverride(nestedLink, exe);
        Check(list.Read().Single().HasOverride, "per-category process mapping");
        File.Delete(nestedLink);
        Check(list.Read().Length == 0, "category removal detected");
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
        Check(entries[1].Kind == Shelf.Firefox && entries[2].Kind == Shelf.Programs && new Processes(entries).Inspect(entries[1]).Phase == Phase.Ready, "no invented browser status");
        Shortcuts.SetOverride(game, exe);
        Check(list.Read()[2].Watch == exe && list.Read()[2].HasOverride, "custom process mapping");
        Shortcuts.SetOverride(game, Shortcuts.Msfs2020);
        Tool msfs = new Shortcuts(folder).Read()[2];
        Check(msfs.ByName && msfs.Watch == "FlightSimulator.exe" && msfs.Target == entries[2].Target,
            "MSFS preset persists across restarts without changing launch target");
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
        ToolCard? Action() => grid.Controls.OfType<ToolCard>().SingleOrDefault();
        Check(Wait(() => Action() is { Text: "Starten", CanActivate: true }), "initial start button");
        var profile = new StartProfile("Probe", [new StartStep(Path.GetFileName(path), 0, true)]);
        var started = dashboard.RunProfile(profile);
        Check(Wait(() => started.IsCompletedSuccessfully), "profile starts a real shortcut and waits for process");
        var marker = Path.Combine(root, "ready.txt");
        Check(Wait(() => File.Exists(marker) && new FileInfo(marker).Length > 0),
            "real .lnk starts program with arguments and working directory");
        using var child = Process.GetProcessById(int.Parse(File.ReadAllText(marker)));
        try
        {
            Check(Wait(() => Action() is { Text: "Fokus", CanActivate: true }), "running switches to Fokus");
            var repeat = dashboard.RunProfile(profile);
            Check(Wait(() => repeat.IsCompletedSuccessfully), "repeat profile skips running process");
            var gated = profile.Steps.Single() with { Confirm = true };
            foreach (bool proceed in new[] { false, true })
            {
                int prompts = 0;
                // Keep the automated publish run independent of modal windows.
                bool Confirm(string title) => ++prompts == 1 && proceed;
                var run = dashboard.RunProfile(new StartProfile("Manuell", [gated, gated]), Confirm);
                Check(Wait(() => run.IsCompletedSuccessfully) && prompts == (proceed ? 2 : 1),
                    "manual confirmation gates the next step: " + proceed);
            }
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
            Shortcuts.SetOverride(steam, "name:" + Path.GetFileName(probe));
            var named = new Shortcuts(root).Read().Single(t => t.IsUrl);
            int pathRequests = 0;
            string? Deny(int _) { pathRequests++; return null; }
            var byName = new Processes([named], Deny).Inspect(named);
            Check(byName.CanFocus && byName.Pid == child.Id && pathRequests == 0,
                "explicit name mapping detects window without opening EXE or querying its path");
            Check(new Processes([launcher], Deny).Inspect(launcher).Phase == Phase.Unknown && pathRequests > 0,
                "ordinary path mapping never falls back to name when access is denied");
            var both = new Processes([named, launcher]);
            Check(both.Inspect(named).CanFocus && both.Inspect(launcher).CanFocus,
                "independent name and path mappings coexist");
            Shortcuts.SetOverride(path, "name:" + Path.GetFileName(probe));
            Check(Wait(() => Action()?.Entry.Tool.ByName == true && Action()!.Entry.State.CanFocus),
                "live dashboard switches to name mapping for focus");
            File.Delete(steam);
            dashboard.Activate();
            Action()!.PerformClick();
            Check(Wait(() => !IsIconic(external.Window)), "Fokus restores the minimized window");
            Check(Wait(() => GetForegroundWindow() == external.Window), "Fokus brings window to foreground");
            Check(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(probe)).Length == 1,
                "Fokus did not start a second instance");
            var owned = dashboard.ActiveRuns.Single().Programs.Single();
            Check(owned.Process.Id == child.Id, "only the original run owns the process, skipped runs do not");
            string manualFolder = Directory.CreateDirectory(Path.Combine(root, "manual")).FullName;
            using var manual = Process.Start(new ProcessStartInfo(probe, "--probe")
                { WorkingDirectory = manualFolder, UseShellExecute = false })!;
            try
            {
                Check(Wait(() => File.Exists(Path.Combine(manualFolder, "ready.txt"))),
                    "second instance of the same EXE started independently");
                bool askedForForce = false;
                var close = owned.CloseAsync(_ => { askedForForce = true; return false; });
                Check(Wait(() => close.IsCompletedSuccessfully && child.HasExited) && !askedForForce,
                    "profile closes its own program normally");
                Check(!manual.HasExited, "independent instance stays open");
                Check(Wait(() => dashboard.ActiveRuns.Count == 0), "finished profile is removed");
            }
            finally
            {
                if (!manual.HasExited) { manual.Kill(); manual.WaitForExit(); }
            }
            Check(Wait(() => child.HasExited && Action() is { Text: "Starten", CanActivate: true }),
                "external exit restores Starten");
            Check(new Processes([named], Deny).Inspect(named).Phase == Phase.Ready,
                "name mapping is ready after exit without requiring a readable EXE");
            Shortcuts.SetOverride(path, null);
            File.Delete(path);
            Check(Wait(() => Action() == null), "dashboard detects removal without restart");
        }
        finally
        {
            if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
            dashboard.Close();
        }
    }

    private static void TestMonitorLock(string folder)
    {
        var main = new Rectangle(0, 0, 3840, 2160);
        var left = new Rectangle(-1920, 0, 1920, 1040);
        Check(MonitorLock.Overlaps(main, new Rectangle(-10, 10, 20, 20))
            && !MonitorLock.Overlaps(main, new Rectangle(-100, 0, 100, 100)),
            "MonitorLock detects partial overlap but not a touching edge");
        Check(MonitorLock.Fit(new Rectangle(2000, 900, 2600, 1400), left) == left,
            "MonitorLock fits oversized windows on negative-coordinate monitor");
        Check(MonitorLock.Translate(new Rectangle(100, 200, 500, 300), main, left)
            == new Rectangle(-1820, 200, 500, 300), "MonitorLock translates to another monitor");
        Check(MonitorLock.IsAllowed("FlightSimulator", [])
            && MonitorLock.IsAllowed("flightsimulator2024.EXE", [])
            && MonitorLock.IsAllowed("BeyondATC", ["BeyondATC.exe"])
            && !MonitorLock.IsAllowed("FlightSimulatorHelper", [])
            && !MonitorLock.IsAllowed("BeyondATC.Other", ["BeyondATC.exe"]),
            "MonitorLock exact executable exceptions include MSFS and its own windows");
        using var guard = new MonitorLock(_ => { }, _ => { });
        Check(!guard.Active && !guard.Start("nonexistent-display", []) && !guard.Active,
            "MonitorLock is off by default and unavailable monitor is rejected");
        var settings = DashboardSettings.Load(folder);
        settings.ProtectedMonitor = "test-display";
        settings.MonitorExceptions = ["BeyondATC.exe"];
        settings.Save(folder);
        var restored = DashboardSettings.Load(folder);
        Check(restored.ProtectedMonitor == "test-display" && restored.MonitorExceptions.SequenceEqual(["BeyondATC.exe"]),
            "MonitorLock selection and exceptions persist, without automatic activation");
        using var form = new MainWindow(folder, monitor: false);
        form.Show();
        Check(form.Controls.OfType<Button>().Any(b => b.Text == "Lock aus" && b.Visible),
            "MonitorLock toggle is visible and initially off");
        form.Close();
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
            var content = form.Controls.OfType<Panel>().Single();
            Check(form.Controls.Cast<Control>().Where(c => c.Visible).All(c => form.ClientRectangle.Contains(c.Bounds))
                && content.Controls.OfType<ToolCard>().Where(c => c.Visible)
                    .All(c => c.Left >= 0 && c.Right <= content.ClientSize.Width),
                $"no horizontal overflow in {name}");
            using var image = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
            image.Save($"TestResults/{name}.png", System.Drawing.Imaging.ImageFormat.Png);
        }
        Capture("Leer");
        Entry Example(string name, string exe, Phase phase, bool tray = false) =>
            new(new Tool(Path.Combine(folder, name + ".lnk"), exe, exe),
                new State(phase, 1, phase == Phase.Running && !tray ? 1 : 0));
        Entry[] examples = [
            Example("Audio Mixer", "Mixer.exe", Phase.Running),
            Example("Bodenfunk", "GroundRadio.exe", Phase.Running, true),
            Example("Charts", "Charts.exe", Phase.Ready),
            Example("Checklist", "Checklist.exe", Phase.Ready),
            Example("Flight Tracker", "Tracker.exe", Phase.Running),
            Example("Flugplanung", "FlightPlan.exe", Phase.Ready),
            Example("Gerätesteuerung", "Controls.exe", Phase.Running, true),
            Example("Ground Services", "Ground.exe", Phase.Ready),
            Example("Radio Panel", "Radio.exe", Phase.Running),
            Example("Sensoren", "Sensors.exe", Phase.Running, true),
            Example("Tablet", "Tablet.exe", Phase.Running, true),
            Example("Traffic", "Traffic.exe", Phase.Ready),
            Example("Wetter", "Wetter.exe", Phase.Unknown)
        ];
        foreach (int dpi in new[] { 96, 120, 144, 192 })
        {
            Check(DashboardLayout.Columns((1080 - 36 - 20) * dpi / 96, 10 * dpi / 96, dpi, 100, false) == 7,
                $"seven columns in example with scrollbar at {dpi} DPI");
        }
        foreach (int dpi in new[] { 96, 120, 144 })
        {
            Check(DashboardLayout.Columns(1918 - 36 * dpi / 96, 10 * dpi / 96, dpi, 100, false) == 7,
                $"seven columns at Full HD and {dpi} DPI");
        }
        form.ClientSize = form.LogicalToDeviceUnits(new Size(1080, 540));
        form.Render(examples);
        Capture("Beispiel");
        var grid = form.Controls.OfType<Panel>().Single();
        ToolCard[] VisibleCards() => grid.Controls.OfType<ToolCard>().Where(c => c.Visible)
            .OrderBy(c => c.Top).ThenBy(c => c.Left).ToArray();
        int Count() => VisibleCards().Length;
        int rows = VisibleCards().Select(c => c.Top).Distinct().Count();
        Check(Count() == 13 && rows == 2,
            $"13 cards in two rows (actual: {Count()} cards, {rows} rows, {form.DeviceDpi} DPI, grid {grid.ClientSize})");
        Check(VisibleCards()[1].Text == "Aktiv" && !VisibleCards()[1].CanActivate,
            "background-only tool has no dead focus button");
        var search = form.Controls.OfType<TextBox>().Single();
        search.Text = "RADIO";
        Check(Count() == 2, "search includes hidden EXE names");
        search.Clear();
        Button ButtonNamed(string text) => form.Controls.OfType<Button>().Single(b => b.Text.StartsWith(text));
        ButtonNamed("Läuft").PerformClick();
        Check(Count() == 7, "running filter");
        ButtonNamed("Alle").PerformClick();
        var zoom = form.Controls.OfType<TrackBar>().Single();
        zoom.Value = 150;
        form.ClientSize = form.LogicalToDeviceUnits(new Size(740, 540));
        Capture("Kompakt");
        Check(grid.VerticalScroll.Visible && !grid.HorizontalScroll.Visible,
            "narrow layout scrolls vertically only");
        grid.AutoScrollPosition = new Point(0, 1000);
        search.Text = "traffic";
        Check(Count() == 1 && grid.AutoScrollPosition.Y == 0 && !grid.VerticalScroll.Visible,
            "search resets scroll position");
        search.Clear();
        Check(Count() == 13 && grid.VerticalScroll.Visible, "all cards return after clearing search");

        form.ClientSize = form.LogicalToDeviceUnits(new Size(1080, 540));
        zoom.Value = 100;
        zoom.Value = 70;
        Check(VisibleCards().All(c => c.Top == 0 || c.Top > c.Height) &&
            VisibleCards().Count(c => c.Top == 0) > 7, "slider fits more tiles");
        zoom.Value = 100;
        var old = VisibleCards();
        form.Reorder(old[0], old[3]);
        form.Render(examples);
        Check(VisibleCards()[3] == old[0], "custom order persists through polling");
        Check(VisibleCards().Select(c => c.Entry.Tool.Link).Distinct().Count() == 13,
            "reordering preserves all shortcuts");
        Entry[] extra = [
            new(new Tool(Path.Combine(folder,"Firefox","Flugplanung.url"),"https://example.org",null,Kind:Shelf.Firefox),new(Phase.Ready)),
            new(new Tool(Path.Combine(folder,"Ordner","Flugpläne.lnk"),folder,null,Kind:Shelf.Folders),new(Phase.Ready))
        ];
        form.Render([..examples,..extra]);
        ButtonNamed("Firefox-Favoriten").PerformClick();
        Check(Count()==1 && VisibleCards()[0].Text=="Öffnen","Firefox shelf");
        Capture("Firefox");
        ButtonNamed("Ordner").PerformClick();
        Check(Count()==1 && VisibleCards()[0].Entry.Tool.Kind==Shelf.Folders,"folder shelf");
        Capture("Ordner");
        ButtonNamed("Programme").PerformClick();
        Check(Count()==13,"programs shelf");
        var categorized = examples.Select((item, i) => item with { Tool = item.Tool with
        {
            Link = Path.Combine(folder, i < 8 ? "Flug und Cockpit" : "Hilfsprogramme",
                Path.GetFileName(item.Tool.Link))
        }}).ToArray();
        ButtonNamed("Symbole").PerformClick();
        form.Render(categorized);
        Capture("Symbole");
        Check(grid.Controls.OfType<Label>().Count(l => l.Visible) == 2, "two folder headings");
        search.Text = "hilfsprogramme";
        Check(Count() == 5, "search by category");
        search.Clear();
        var tiles = VisibleCards();
        form.Reorder(tiles[0], tiles[1]);
        form.Reorder(tiles[0], tiles[10]);
        Check(VisibleCards()[1] == tiles[0], "sort within folder without moving links between categories");
        zoom.Value = 75;
        form.Close();
        using var reopened = new MainWindow(folder, monitor: false);
        reopened.Show();
        reopened.Render(categorized);
        var panel = reopened.Controls.OfType<Panel>().Single();
        Check(reopened.Controls.OfType<TrackBar>().Single().Value == 75 &&
            panel.Controls.OfType<Label>().Count(l => l.Visible) == 2 &&
            panel.Controls.OfType<ToolCard>().Single(c => c.TabIndex == 1).Entry == categorized[0],
            "size, view and order restored after restart");
        reopened.Close();
        File.WriteAllText(Path.Combine(folder, "Status", "layout.json"), "{");
        Check(DashboardSettings.Load(folder).Zoom == 100, "malformed settings fall back to defaults");
    }
}

