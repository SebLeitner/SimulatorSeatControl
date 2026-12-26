using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SeatControl;

internal enum Phase { Ready, Running, Starting, Unknown, Broken }

internal readonly record struct State(Phase Phase, int Pid = 0, nint Window = 0, string? Hint = null)
{
    public bool CanFocus => Phase == Phase.Running && Window != 0;
    public bool CanStart => Phase is Phase.Ready or Phase.Unknown;
    public string Label => Phase switch
    {
        Phase.Running => Window == 0 ? "Läuft · kein Fenster" : "Läuft",
        Phase.Starting => "Startet …",
        Phase.Unknown => "Status offen",
        Phase.Broken => "Verknüpfung prüfen",
        _ => "Bereit"
    };
    public string Action => Phase == Phase.Running ? "Fokus" : "Starten";
}

internal sealed record Entry(Tool Tool, State State);

internal sealed class Processes
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly Dictionary<string, State> running = new(Paths);
    private readonly HashSet<string> unreadable = new(Paths);
    private readonly string? scanError;

    public Processes(IEnumerable<Tool> tools) : this(tools, ImagePath) { }

    internal Processes(IEnumerable<Tool> tools, Func<int, string?> readPath)
    {
        var wanted = tools.Where(t => t.Watch != null).Select(t => t.Watch!).ToHashSet(Paths);
        if (wanted.Count == 0) return;
        var byName = wanted.Where(p => !Path.IsPathFullyQualified(p)).ToHashSet(Paths);
        var paths = wanted.Where(p => Path.IsPathFullyQualified(p)).ToHashSet(Paths);
        var pathNames = paths.Select(p => Path.GetFileNameWithoutExtension(p)).ToHashSet(Paths);
        var names = wanted.Select(p => Path.GetFileNameWithoutExtension(p)).ToHashSet(Paths);
        using var self = Process.GetCurrentProcess();
        int session = self.SessionId;
        Process[] all;
        try { all = Process.GetProcesses(); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            scanError = e.Message;
            return;
        }

        // One snapshot per refresh. Open handles only for matching file names in this session.
        foreach (var process in all)
        {
            using (process)
            {
                string? name = null;
                try
                {
                    name = process.ProcessName;
                    if (!names.Contains(name) || process.SessionId != session) continue;
                    string file = name + ".exe";
                    if (byName.Contains(file))
                    {
                        // This explicit mapping works even when Windows denies file and image-path access.
                        running[file] = running.ContainsKey(file)
                            ? new State(Phase.Running, Hint: "Mehrere Prozesse mit diesem Namen. Fokus ist nicht eindeutig.")
                            : WindowState(process);
                    }
                    if (!pathNames.Contains(name)) continue;
                    string? path = readPath(process.Id);
                    if (path == null)
                    {
                        unreadable.Add(name);
                        continue;
                    }
                    if (!paths.Contains(path)) continue;
                    State found = WindowState(process);
                    if (!running.ContainsKey(path) || found.CanFocus) running[path] = found;
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // May have exited, or Windows denied access. Keep path matches strict.
                    if (name != null) unreadable.Add(name);
                }
            }
        }
    }

    private static State WindowState(Process process)
    {
        nint window;
        try { window = process.MainWindowHandle; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { window = 0; }
        return new State(Phase.Running, process.Id, window,
            window == 0 ? "Kein sichtbares Hauptfenster. Sieh im Infobereich der Taskleiste nach."
                        : $"Zum Fenster wechseln · PID {process.Id}");
    }

    public State Inspect(Tool tool)
    {
        if (tool.Error != null) return new State(Phase.Broken, Hint: tool.Error);
        if (tool.Watch != null && running.TryGetValue(tool.Watch, out State found)) return found;
        if (!tool.IsUrl && tool.Target != null && !tool.Target.StartsWith(@"\\")
            && !File.Exists(tool.Target) && !Directory.Exists(tool.Target))
            return new State(Phase.Broken, Hint: $"Ziel fehlt oder ist nicht erreichbar.\n{tool.Target}");

        if (tool.Kind != Shelf.Programs) return new State(Phase.Ready, Hint: tool.Kind == Shelf.Firefox ? "In Firefox öffnen" : "Im Explorer öffnen");
        if (tool.Watch == null)
            return new State(Phase.Unknown, Hint: "Über das Menü ⋯ kannst du die EXE für die Statuserkennung wählen.");
        if (scanError != null || unreadable.Contains(Path.GetFileNameWithoutExtension(tool.Watch)))
            return new State(Phase.Unknown, Hint: scanError ?? "Windows gibt den Prozesspfad nicht frei.");
        if (tool.HasOverride && !tool.ByName && !File.Exists(tool.Watch))
            return new State(Phase.Unknown, Hint: $"Zugeordnete EXE nicht gefunden.\n{tool.Watch}");
        return new State(Phase.Ready, Hint: "Über die Verknüpfung starten");
    }

    private static bool StillMatches(Tool tool, int pid)
    {
        if (tool.Watch == null) return false;
        if (!tool.ByName) return Paths.Equals(ImagePath(pid), tool.Watch);
        try
        {
            using var process = Process.GetProcessById(pid);
            using var self = Process.GetCurrentProcess();
            return process.SessionId == self.SessionId && Paths.Equals(process.ProcessName + ".exe", tool.Watch);
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public static void Focus(Tool tool, State state)
    {
        nint window = state.Window;
        GetWindowThreadProcessId(window, out int pid);
        if (!state.CanFocus || pid != state.Pid || !StillMatches(tool, pid))
            throw new InvalidOperationException("Das Fenster ist nicht mehr verfügbar. Bitte erneut versuchen.");

        const int restore = 9;
        if (IsIconic(window)) ShowWindowAsync(window, restore);
        nint popup = GetLastActivePopup(window);
        if (popup != 0 && IsWindowVisible(popup) && IsWindowEnabled(popup)) window = popup;
        if (!SetForegroundWindow(window))
            throw new InvalidOperationException("Windows hat den Fokuswechsel abgelehnt. Bitte über die Taskleiste wechseln.");
    }

    internal static string? ImagePath(int pid)
    {
        const int queryLimitedInformation = 0x1000;
        using var handle = OpenProcess(queryLimitedInformation, false, pid);
        if (handle.IsInvalid) return null;
        var buffer = new StringBuilder(32768);
        int size = buffer.Capacity;
        return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString() : null;
    }

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags,
        [Out] StringBuilder path, ref int length);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern nint GetLastActivePopup(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}

// The temporary lock applies to every shortcut for one EXE, including rapid double clicks.
internal sealed class PendingStarts
{
    private readonly Dictionary<string, long> expires = new(StringComparer.OrdinalIgnoreCase);

    public void Add(Tool tool, long now) => expires[tool.Watch ?? tool.Link] =
        now + (tool.Watch == null ? 1800 : 12000);

    public State Merge(Tool tool, State observed, long now)
    {
        string key = tool.Watch ?? tool.Link;
        if (!expires.TryGetValue(key, out long expiry)) return observed;
        if (observed.Phase is Phase.Running or Phase.Broken || now >= expiry)
        {
            expires.Remove(key);
            return observed;
        }
        return new State(Phase.Starting, Hint: "Start angefordert");
    }
}
