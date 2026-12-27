using System.Text.Json;

namespace SeatControl;

// Paths are relative to Tools so portable installations can be moved intact.
internal sealed class DashboardSettings
{
    public const int Minimum = 70, Maximum = 150;
    public int Zoom { get; set; } = 100;
    public bool Symbols { get; set; }
    public List<string> Order { get; set; } = [];
    public Dictionary<string, string> Titles { get; set; } = new();
    public Dictionary<string, string> Icons { get; set; } = new();
    public List<StartProfile> Profiles { get; set; } = [];
    public ObsSettings Obs { get; set; } = new();
    public string? ProtectedMonitor { get; set; }
    public List<string> MonitorExceptions { get; set; } = [];

    private static string FileName(string folder) => Path.Combine(folder, "Status", "layout.json");

    public static DashboardSettings Load(string folder)
    {
        try
        {
            var path = FileName(folder);
            if (!File.Exists(path)) return new();
            var settings = JsonSerializer.Deserialize<DashboardSettings>(File.ReadAllText(path)) ?? new();
            settings.Obs ??= new();
            settings.Obs.Normalize();
            settings.Titles ??= new();
            settings.Icons ??= new();
            settings.Profiles = (settings.Profiles ?? []).Where(p => p?.Steps != null && !string.IsNullOrWhiteSpace(p.Name)
                && p.Steps.All(s => s != null && !string.IsNullOrEmpty(s.Key) && s.Delay is >= 0 and <= 600)).ToList();
            settings.Zoom = Math.Clamp(settings.Zoom, Minimum, Maximum);
            settings.Order = (settings.Order ?? []).Where(k => !string.IsNullOrEmpty(k))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            settings.MonitorExceptions = (settings.MonitorExceptions ?? []).Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Save(string folder)
    {
        string path = FileName(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public Entry[] Sorted(string folder, Entry[] entries)
    {
        if (Order.Count == 0) return entries;
        var index = Order.Select((key, i) => (key, i))
            .ToDictionary(p => p.key, p => p.i, StringComparer.OrdinalIgnoreCase);
        return entries.OrderBy(item =>
            index.GetValueOrDefault(Path.GetRelativePath(folder, item.Tool.Link), int.MaxValue)).ToArray();
    }
}

internal static class DashboardLayout
{
    // At 100% prefer seven compact columns on a desktop. The minimum keeps narrow windows usable.
    public static int Columns(int available, int gap, int dpi, int zoom, bool symbols)
    {
        int D(int n) => (int)Math.Round(n * dpi / 96d);
        int pitch = symbols ? D(122) : Math.Clamp((available + gap) / 7, D(138), D(276));
        return Math.Max(1, (available + gap) / Math.Max(1, pitch * zoom / 100));
    }
}

