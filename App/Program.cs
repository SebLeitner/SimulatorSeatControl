namespace SeatControl;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var instance = new Mutex(true, @"Local\SimulatorSeatControl", out bool first);
        if (!first)
        {
            MessageBox.Show("SimulatorSeatControl läuft bereits.", "SimulatorSeatControl");
            return;
        }
        using var window = new MainWindow(Path.Combine(AppContext.BaseDirectory, "Tools"));
        Application.Run(window);
    }
}

// Shell COM calls and process enumeration stay off the UI thread. A manual refresh invalidates
// the link cache. Ordinary ticks still pick up file additions, changes, deletions and EXE exits.
internal sealed class MonitorLoop(string folder, Action<Entry[], string?> publish)
{
    private readonly object gate = new();
    private bool stop, refresh;

    public void Start()
    {
        var worker = new Thread(Run) { IsBackground = true, Name = "Tool status" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public void Signal(bool quit = false)
    {
        lock (gate)
        {
            stop |= quit;
            refresh = true;
            Monitor.Pulse(gate);
        }
    }

    private void Run()
    {
        var shortcuts = new Shortcuts(folder);
        bool reload = true;
        while (true)
        {
            Entry[] entries;
            string? error = null;
            try
            {
                var tools = shortcuts.Read(reload);
                var processes = new Processes(tools);
                entries = tools.Select(t => new Entry(t, processes.Inspect(t))).ToArray();
            }
            catch (Exception e)
            {
                entries = [];
                error = e.Message;
            }
            lock (gate)
            {
                if (stop) return;
                if (!refresh) publish(entries, error);
                if (!refresh) Monitor.Wait(gate, 2000);
                if (stop) return;
                reload = refresh;
                refresh = false;
            }
        }
    }
}
