using System.Runtime.InteropServices;

namespace SeatControl;

// Windows Raw Input observes HID reports while another application has the focus.
// No exclusive acquisition and no simulated keyboard input; MSFS keeps its own input.
internal sealed record JoystickButton(string Device, int Report, int Usage)
{
    public bool Matches(JoystickButton other) =>
        StringComparer.OrdinalIgnoreCase.Equals(Device, other.Device) && Report == other.Report && Usage == other.Usage;

    public string Caption
    {
        get
        {
            var id = System.Text.RegularExpressions.Regex.Match(Device, "VID_[0-9A-F]{4}&PID_[0-9A-F]{4}",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return $"{(id.Success ? id.Value.ToUpperInvariant().Replace("VID_", "").Replace("&PID_", ":") : "HID")} · Taste {Usage} (Report {Report})";
        }
    }
}

internal readonly record struct ButtonTransition(int Usage, bool Pressed);

internal sealed class ButtonEdges
{
    private readonly Dictionary<int, HashSet<int>> previous = new();

    // Establish a baseline for each report ID. Never activate on the first report of
    // a newly attached device (it may already have a button held down).
    public ButtonTransition[] Update(int report, IEnumerable<int> usages)
    {
        var current = usages.ToHashSet();
        ButtonTransition[] changes = previous.TryGetValue(report, out var old)
            ? old.Except(current).Order().Select(u => new ButtonTransition(u, false))
                .Concat(current.Except(old).Order().Select(u => new ButtonTransition(u, true))).ToArray()
            : [];
        previous[report] = current;
        return changes;
    }

    // USB removal is equivalent to releasing every held button.
    public (int Report, int Usage)[] ReleaseAll()
    {
        var held = previous.SelectMany(p => p.Value.Select(u => (p.Key, u))).ToArray();
        previous.Clear();
        return held;
    }
}

internal sealed class JoystickInput : NativeWindow, IDisposable
{
    private const int WmInput = 0xff, WmDeviceChange = 0xfe, RimHid = 2;
    private const uint RidInput = 0x10000003, RidiName = 0x20000007, RidiPreparsed = 0x20000005;
    private const uint InputSink = 0x100, DevNotify = 0x2000, Remove = 1;
    private const int HidSuccess = 0x00110000;
    private static readonly ushort[] Usages = [4, 5, 8]; // joystick, gamepad, multi-axis controller
    private readonly Dictionary<IntPtr, Device> devices = new();
    private readonly Action<JoystickButton, bool> changed;
    private bool registered;

    private sealed record Device(string Path, byte[] Preparsed, uint MaxButtons, ButtonEdges Edges);

    public JoystickInput(Action<JoystickButton, bool> changed)
    {
        this.changed = changed;
        CreateHandle(new CreateParams { Caption = "SeatControl joystick input", Parent = new IntPtr(-3) });
        var registrations = Usages.Select(u => new RawDevice(1, u, InputSink | DevNotify, Handle)).ToArray();
        if (!RegisterRawInputDevices(registrations, (uint)registrations.Length, (uint)Marshal.SizeOf<RawDevice>()))
        {
            int error = Marshal.GetLastWin32Error();
            DestroyHandle();
            throw new System.ComponentModel.Win32Exception(error, "Joystick-Eingabe konnte nicht registriert werden.");
        }
        registered = true;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmDeviceChange)
        {
            // Both removal and arrival invalidate handles and held-button baselines.
            if (devices.Remove(m.LParam, out var device))
                foreach (var (report, usage) in device.Edges.ReleaseAll())
                    changed(new JoystickButton(device.Path, report, usage), false);
        }
        else if (m.Msg == WmInput)
        {
            Read(m.LParam);
        }
        base.WndProc(ref m);
    }

    private void Read(IntPtr input)
    {
        uint size = 0, headerSize = (uint)Marshal.SizeOf<RawHeader>();
        if (GetRawInputData(input, RidInput, IntPtr.Zero, ref size, headerSize) != 0 ||
            size < headerSize + 8 || size > 1_048_576) return;
        IntPtr memory = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(input, RidInput, memory, ref size, headerSize) != size) return;
            var header = Marshal.PtrToStructure<RawHeader>(memory);
            if (header.Type != RimHid || header.Device == IntPtr.Zero) return;
            int reportSize = Marshal.ReadInt32(memory, (int)headerSize);
            int count = Marshal.ReadInt32(memory, (int)headerSize + 4);
            if (reportSize <= 0 || count <= 0 || (long)reportSize * count > size - headerSize - 8) return;
            if (!devices.TryGetValue(header.Device, out var device))
            {
                device = Open(header.Device);
                if (device == null) return;
                devices.Add(header.Device, device);
            }
            var report = new byte[reportSize];
            var usages = new ushort[device.MaxButtons];
            for (int i = 0; i < count; i++)
            {
                Marshal.Copy(IntPtr.Add(memory, (int)headerSize + 8 + i * reportSize), report, 0, reportSize);
                uint length = device.MaxButtons;
                // HID reports include a report ID byte (zero if there are no numbered reports).
                if (HidP_GetUsages(0, 9, 0, usages, ref length, device.Preparsed, report, (uint)reportSize) != HidSuccess ||
                    length > device.MaxButtons) continue;
                foreach (var edge in device.Edges.Update(report[0], usages.Take((int)length).Select(u => (int)u)))
                    changed(new JoystickButton(device.Path, report[0], edge.Usage), edge.Pressed);
            }
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private static Device? Open(IntPtr handle)
    {
        uint chars = 0;
        if (GetRawInputDeviceInfo(handle, RidiName, IntPtr.Zero, ref chars) != 0 || chars == 0 || chars > 32768) return null;
        IntPtr name = Marshal.AllocHGlobal(checked((int)chars * 2));
        try
        {
            if (GetRawInputDeviceInfo(handle, RidiName, name, ref chars) == uint.MaxValue) return null;
            string? path = Marshal.PtrToStringUni(name, (int)chars)?.TrimEnd('\0');
            if (string.IsNullOrEmpty(path)) return null;
            uint size = 0;
            if (GetRawInputDeviceInfo(handle, RidiPreparsed, IntPtr.Zero, ref size) != 0 || size == 0 || size > 1_048_576)
                return null;
            IntPtr data = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputDeviceInfo(handle, RidiPreparsed, data, ref size) == uint.MaxValue) return null;
                var preparsed = new byte[size];
                Marshal.Copy(data, preparsed, 0, (int)size);
                uint buttons = HidP_MaxUsageListLength(0, 9, preparsed);
                return buttons is > 0 and <= 4096 ? new Device(path, preparsed, buttons, new ButtonEdges()) : null;
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        finally { Marshal.FreeHGlobal(name); }
    }

    public void Dispose()
    {
        if (registered)
        {
            var registrations = Usages.Select(u => new RawDevice(1, u, Remove, IntPtr.Zero)).ToArray();
            RegisterRawInputDevices(registrations, (uint)registrations.Length, (uint)Marshal.SizeOf<RawDevice>());
            registered = false;
        }
        if (Handle != IntPtr.Zero) DestroyHandle();
        devices.Clear();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct RawDevice(ushort page, ushort usage, uint flags, IntPtr target)
    {
        public readonly ushort Page = page, Usage = usage;
        public readonly uint Flags = flags;
        public readonly IntPtr Target = target;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct RawHeader
    {
        public uint Type, Size;
        public IntPtr Device, WParam;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(RawDevice[] devices, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr raw, uint command, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)]
    private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("hid.dll")]
    private static extern uint HidP_MaxUsageListLength(int type, ushort page, [In] byte[] preparsed);
    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(int type, ushort page, ushort collection, [Out] ushort[] usages,
        ref uint length, [In] byte[] preparsed, [In] byte[] report, uint reportLength);
}
