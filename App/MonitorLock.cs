using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SeatControl;

// Soft lock: remember safe positions and return ordinary desktop windows after a move.
// No keyboard/mouse trapping, foreground forcing, injection or simulator integration.
internal sealed class MonitorLock : IDisposable
{
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 300 };
    private readonly Dictionary<nint, SafePosition> safe = new();
    private readonly Dictionary<nint, long> retry = new();
    private readonly HashSet<nint> moving = [];
    private readonly WinEvent callback;
    private readonly List<nint> hooks = [];
    private HashSet<string> allowed = new(StringComparer.OrdinalIgnoreCase);
    private string? device;
    private Rectangle protectedBounds;
    private string topology = "";
    private bool scanning, disposed;
    private readonly Action<string> stopped;
    private readonly Action<string> notice;

    private record SafePosition(int Pid, string Device, Rectangle Bounds);

    public MonitorLock(Action<string> stopped, Action<string> notice)
    {
        this.stopped = stopped;
        this.notice = notice;
        callback = OnWinEvent;
        timer.Tick += (_, _) => Scan();
    }

    public bool Active => device != null;

    internal static bool IsAllowed(string process, IEnumerable<string> exceptions)
    {
        static string Normalize(string p) => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p[..^4] : p;
        string name = Normalize(process);
        return name.Equals("FlightSimulator", StringComparison.OrdinalIgnoreCase)
            || name.Equals("FlightSimulator2024", StringComparison.OrdinalIgnoreCase)
            || exceptions.Any(p => name.Equals(Normalize(p), StringComparison.OrdinalIgnoreCase));
    }

    internal static bool Overlaps(Rectangle a, Rectangle b)
    {
        Rectangle intersection = Rectangle.Intersect(a, b);
        return intersection.Width > 0 && intersection.Height > 0;
    }

    internal static Rectangle Fit(Rectangle window, Rectangle area)
    {
        int width = Math.Clamp(window.Width, 1, area.Width);
        int height = Math.Clamp(window.Height, 1, area.Height);
        return new Rectangle(Math.Clamp(window.X, area.Left, area.Right - width),
            Math.Clamp(window.Y, area.Top, area.Bottom - height), width, height);
    }

    internal static Rectangle Translate(Rectangle window, Rectangle from, Rectangle to) =>
        Fit(new Rectangle(to.X + (window.X - from.X), to.Y + (window.Y - from.Y),
            window.Width, window.Height), to);

    private static string Topology(Screen[] screens) =>
        string.Join("|", screens.OrderBy(s => s.DeviceName).Select(s => $"{s.DeviceName}:{s.Bounds}"));

    public bool Start(string selected, IEnumerable<string> exceptions)
    {
        Stop();
        var screens = Screen.AllScreens;
        var target = screens.FirstOrDefault(s => s.DeviceName == selected);
        if (target == null || screens.Length < 2) return false;
        // Observe move/size operations so keyboard-driven dragging is also left alone.
        nint hook = SetWinEventHook(0x000A, 0x000B, 0, callback, 0, 0, 0);
        if (hook == 0) return false;
        hooks.Add(hook);
        allowed = new HashSet<string>(exceptions, StringComparer.OrdinalIgnoreCase);
        device = target.DeviceName;
        protectedBounds = target.Bounds;
        topology = Topology(screens);
        timer.Start();
        return true;
    }

    public void Stop()
    {
        device = null;
        timer.Stop();
        foreach (nint hook in hooks) UnhookWinEvent(hook);
        hooks.Clear();
        safe.Clear();
        retry.Clear();
        moving.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        Stop();
        timer.Dispose();
        disposed = true;
    }

    private void OnWinEvent(nint hook, uint evt, nint hwnd, int obj, int child, uint thread, uint time)
    {
        if (!Active || hwnd == 0 || obj != 0 || child != 0) return;
        if (evt == 0x000A) moving.Add(hwnd);
        else if (evt == 0x000B) moving.Remove(hwnd);
    }

    private void Scan()
    {
        if (!Active || scanning) return;
        scanning = true;
        try
        {
            var screens = Screen.AllScreens;
            var target = screens.FirstOrDefault(s => s.DeviceName == device);
            if (target == null || screens.Length < 2 || Topology(screens) != topology)
            {
                Stop();
                stopped("MonitorLock aus: Bildschirmkonfiguration geändert.");
                return;
            }
            // Never fight the mouse while a user is dragging or interacting with windows.
            if ((Control.MouseButtons & (MouseButtons.Left | MouseButtons.Right | MouseButtons.Middle)) != 0)
                return;
            var destinations = screens.Where(s => s.DeviceName != device).ToArray();
            var seen = new HashSet<nint>();
            var processNames = new Dictionary<int, string?>();
            EnumWindows((hwnd, _) =>
            {
                seen.Add(hwnd);
                if (moving.Contains(hwnd) || !Candidate(hwnd)) return true;
                GetWindowThreadProcessId(hwnd, out int pid);
                if (!processNames.TryGetValue(pid, out string? name))
                {
                    name = ProcessName(pid);
                    processNames[pid] = name;
                }
                if (name == null || IsAllowed(name, allowed)) return true;
                if (!GetWindowRect(hwnd, out RECT native)) return true;
                Rectangle bounds = native.Rectangle;
                Rectangle visible = DwmGetWindowAttribute(hwnd, 9, out RECT frame, Marshal.SizeOf<RECT>()) == 0
                    ? frame.Rectangle : bounds;
                if (visible.Width <= 0 || visible.Height <= 0) return true;
                safe.TryGetValue(hwnd, out SafePosition? previous);
                if (previous?.Pid != pid) previous = null;
                if (!Overlaps(visible, protectedBounds))
                {
                    var screen = Screen.FromRectangle(visible);
                    if (screen.DeviceName != device)
                    {
                        safe[hwnd] = new(pid, screen.DeviceName, bounds);
                        retry.Remove(hwnd);
                    }
                    return true;
                }

                long now = Environment.TickCount64;
                if (retry.TryGetValue(hwnd, out long next) && now < next) return true;
                var destination = destinations.FirstOrDefault(s => s.DeviceName == previous?.Device)
                    ?? destinations.OrderByDescending(s => IntersectionArea(visible, s.Bounds))
                        .ThenBy(s => Distance(visible, s.Bounds)).First();
                // Re-check the process so a recycled HWND cannot move an unrelated window.
                GetWindowThreadProcessId(hwnd, out int currentPid);
                if (currentPid != pid) return true;
                bool success = Move(hwnd, bounds, previous?.Bounds, target, destination);
                retry[hwnd] = now + (success ? 1200 : 5000);
                if (!success) notice("MonitorLock: Ein Fenster konnte nicht verschoben werden.");
                return true;
            }, 0);

            foreach (var hwnd in safe.Keys.Where(h => !seen.Contains(h)).ToArray()) safe.Remove(hwnd);
            foreach (var hwnd in retry.Keys.Where(h => !seen.Contains(h)).ToArray()) retry.Remove(hwnd);
            moving.RemoveWhere(h => !seen.Contains(h));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            Stop();
            stopped("MonitorLock aus: " + e.Message);
        }
        finally { scanning = false; }
    }

    private static long IntersectionArea(Rectangle a, Rectangle b)
    {
        var i = Rectangle.Intersect(a, b);
        return (long)Math.Max(0, i.Width) * Math.Max(0, i.Height);
    }

    private static double Distance(Rectangle a, Rectangle b)
    {
        double x = a.Left + a.Width / 2.0 - b.Left - b.Width / 2.0;
        double y = a.Top + a.Height / 2.0 - b.Top - b.Height / 2.0;
        return x * x + y * y;
    }

    private static string? ProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return null; }
    }

    private static bool Candidate(nint hwnd)
    {
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || GetWindowTextLength(hwnd) == 0
            || hwnd == GetShellWindow()) return false;
        long style = GetWindowLongPtr(hwnd, -20).ToInt64();
        // Ignore shell/overlay/tool/owned dialog windows; only ordinary app windows.
        if ((style & 0x08000000) != 0 || (style & 0x80) != 0 && (style & 0x40000) == 0
            || GetWindow(hwnd, 4) != 0 && (style & 0x40000) == 0) return false;
        var text = new StringBuilder(128);
        GetClassName(hwnd, text, text.Capacity);
        if (text.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        return DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    private static bool Move(nint hwnd, Rectangle bounds, Rectangle? previous, Screen source, Screen destination)
    {
        if (IsZoomed(hwnd))
        {
            // WINDOWPLACEMENT uses workspace coordinates for ordinary windows.
            var placement = new WINDOWPLACEMENT { Length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(hwnd, ref placement)) return false;
            var normal = placement.NormalPosition.Rectangle;
            normal.Offset(source.WorkingArea.X - source.Bounds.X, source.WorkingArea.Y - source.Bounds.Y);
            normal = Translate(normal, source.WorkingArea, destination.WorkingArea);
            normal.Offset(destination.Bounds.X - destination.WorkingArea.X,
                destination.Bounds.Y - destination.WorkingArea.Y);
            placement.NormalPosition = new RECT(normal);
            placement.Flags = 4; // WPF_ASYNCWINDOWPLACEMENT
            return SetWindowPlacement(hwnd, ref placement);
        }
        var result = previous.HasValue ? Fit(previous.Value, destination.WorkingArea)
            : Translate(bounds, source.WorkingArea, destination.WorkingArea);
        const uint noZOrder = 0x0004, noActivate = 0x0010, asyncPosition = 0x4000;
        return SetWindowPos(hwnd, 0, result.X, result.Y, result.Width, result.Height,
            noZOrder | noActivate | asyncPosition);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
        public RECT(Rectangle r) { Left = r.Left; Top = r.Top; Right = r.Right; Bottom = r.Bottom; }
        public readonly Rectangle Rectangle => System.Drawing.Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public uint Length, Flags, ShowCmd;
        public Point MinPosition, MaxPosition;
        public RECT NormalPosition;
    }

    private delegate void WinEvent(nint hook, uint evt, nint hwnd, int obj, int child, uint thread, uint time);
    private delegate bool EnumProc(nint hwnd, nint data);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out int value, int size);
}
