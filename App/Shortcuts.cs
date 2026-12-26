using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;

namespace SeatControl;

internal sealed record Tool(
    string Link, string? Target, string? Watch, bool HasOverride = false, string? Error = null, Shelf Kind = Shelf.Programs)
{
    public string Name
    {
        get
        {
            var name = Path.GetFileNameWithoutExtension(Link);
            foreach (var suffix in new[] { " - Verknüpfung", " – Verknüpfung", " - Shortcut" })
                if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return name[..^suffix.Length].TrimEnd();
            return name;
        }
    }
    public bool ByName => HasOverride && Watch != null && !Path.IsPathFullyQualified(Watch);
    public bool IsUrl => Path.GetExtension(Link).Equals(".url", StringComparison.OrdinalIgnoreCase);
    public string Caption => Watch != null ? Path.GetFileName(Watch)
        : IsUrl && Target != null ? new Uri(Target).Host
        : Target != null ? Path.GetFileName(Target) : Path.GetFileName(Link);
}

internal sealed class Shortcuts(string folder)
{
    // One instance per scanning thread. Never launch while enumerating.
    private readonly Dictionary<string, (DateTime Time, long Size, Tool Tool)> cache = new();

    public Tool[] Read(bool reload = false)
    {
        if (reload) cache.Clear();
        var root = Directory.CreateDirectory(folder);
        foreach (string name in LibraryLinks.Names)
            if (!Directory.Exists(Path.Combine(folder, name))) root.CreateSubdirectory(name);
        var categories = root.EnumerateDirectories()
            .Where(d => !d.Name.Equals("Status", StringComparison.OrdinalIgnoreCase)
                && (d.Attributes & FileAttributes.ReparsePoint) == 0);
        var files = root.EnumerateFiles().Concat(categories.SelectMany(ReadCategory))
            .Concat(categories.Where(d => LibraryLinks.Reserved(d.Name))
                .SelectMany(d => d.EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }))
                .Where(d => !d.Name.Equals("Status", StringComparison.OrdinalIgnoreCase)).SelectMany(ReadCategory))
            .Where(f => Supported(f.FullName))
            .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).ToArray();
        var current = files.Select(f => f.FullName).ToHashSet();
        foreach (var old in cache.Keys.Where(k => !current.Contains(k)).ToArray())
            cache.Remove(old);

        var result = new List<Tool>();
        foreach (var file in files)
        {
            string path = file.FullName;
            try
            {
                if (!cache.TryGetValue(path, out var item) || item.Time != file.LastWriteTimeUtc
                    || item.Size != file.Length)
                {
                    var parsed = Parse(path);
                    item = (file.LastWriteTimeUtc, file.Length, parsed);
                    cache[path] = item;
                }
                result.Add(ApplyOverride(item.Tool));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                or COMException or ArgumentException or InvalidCastException or FormatException)
            {
                result.Add(new Tool(path, null, null, Error: e.Message));
            }
        }
        return result.ToArray();
    }

    private static FileInfo[] ReadCategory(DirectoryInfo directory)
    {
        try { return directory.GetFiles(); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { return []; }
    }

    public static bool Supported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".lnk" or ".url";

    // A common host process cannot identify a specific script, browser tab or Steam game.
    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "python.exe", "pythonw.exe", "py.exe",
        "wscript.exe", "cscript.exe", "rundll32.exe", "explorer.exe", "dotnet.exe",
        "java.exe", "javaw.exe", "node.exe", "steam.exe", "update.exe",
        "msedge.exe", "chrome.exe", "firefox.exe", "msedge_proxy.exe", "chrome_proxy.exe"
    };

    internal static Tool Parse(string path)
    {
        if (Path.GetExtension(path).Equals(".url", StringComparison.OrdinalIgnoreCase))
        {
            string? value = File.ReadLines(path).Select(s => s.Trim())
                .FirstOrDefault(s => s.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?[4..].Trim();
            if (value != null && Uri.TryCreate(value, UriKind.Absolute, out var uri)
                && ((uri.Scheme is "http" or "https" && uri.Host.Length > 0) ||
                    Regex.IsMatch(value, @"\Asteam://(?:rungameid|run)/[0-9]+/?\z", RegexOptions.IgnoreCase)))
                return new Tool(path, uri.AbsoluteUri, null, Kind: uri.Scheme == "steam" ? Shelf.Programs : Shelf.Firefox);
            throw new FormatException("Erlaubt sind Webadressen (HTTP/HTTPS) und Steam-Spielstarts.");
        }

        string? target = ShellTarget(path);
        string? watch = target != null && Path.IsPathFullyQualified(target)
            && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !Hosts.Contains(Path.GetFileName(target)) ? target : null;
        return new Tool(path, target, watch, Kind: Directory.Exists(target) ? Shelf.Folders : Shelf.Programs);
    }

    private static string OverridePath(string link) =>
        Path.Combine(Path.GetDirectoryName(link)!, "Status", Path.GetFileName(link) + ".txt");

    // A name mapping is opt-in. It is an observation key, never an executable to launch.
    internal const string Msfs2020 = "name:FlightSimulator.exe";
    private static bool IsNameMapping(string value) =>
        value.StartsWith("name:", StringComparison.OrdinalIgnoreCase) && value.Length > 9
        && value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && value[5..].IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static Tool ApplyOverride(Tool tool)
    {
        if (tool.Kind != Shelf.Programs) return tool;
        var path = OverridePath(tool.Link);
        if (!File.Exists(path)) return tool;
        string exe = File.ReadAllText(path).Trim();
        if (IsNameMapping(exe))
            return tool with { HasOverride = true, Watch = exe[5..] };
        bool valid = Path.IsPathFullyQualified(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        return tool with { HasOverride = true, Watch = valid ? Path.GetFullPath(exe) : null };
    }

    public static void SetOverride(string link, string? exe)
    {
        string path = OverridePath(link);
        if (exe == null)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }
        bool byName = IsNameMapping(exe);
        if (!byName && (!Path.IsPathFullyQualified(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Bitte eine EXE-Datei auswählen.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, byName ? exe : Path.GetFullPath(exe));
    }

    public static void Launch(Tool tool)
    {
        using var started = Start(tool);
    }

    // The caller owns the process handle, if the shell returned one.
    internal static Process? Start(Tool tool)
    {
        if (!File.Exists(tool.Link) || tool.Error != null || ApplyOverride(Parse(tool.Link)) != tool)
            throw new IOException("Die Verknüpfung wurde geändert. Bitte aktualisieren und erneut versuchen.");

        if (tool.Kind == Shelf.Firefox)
        {
            return Process.Start(LibraryLinks.BrowserStart(LibraryLinks.Firefox(), tool.Target!));
        }
        if (tool.Kind == Shelf.Folders)
        {
            return Process.Start(new ProcessStartInfo(tool.Target!) { UseShellExecute = true });
        }
        // Let Explorer handle .lnk arguments, working directory and window settings.
        // For .url use only the parsed, allowlisted address. No command interpreter.
        return Process.Start(new ProcessStartInfo(tool.IsUrl ? tool.Target! : tool.Link)
        {
            UseShellExecute = true
        });
    }

    internal static bool DirectProgram(Tool tool) =>
        tool.Kind == Shelf.Programs && !tool.IsUrl && tool.Target != null &&
        !Hosts.Contains(Path.GetFileName(tool.Target)) &&
        string.Equals(tool.Target, tool.Watch, StringComparison.OrdinalIgnoreCase);

    private static string? ShellTarget(string link)
    {
        var shellClass = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), true)!;
        var shell = Activator.CreateInstance(shellClass)!;
        try
        {
            ((IPersistFile)shell).Load(link, 0); // STGM_READ
            var buffer = new StringBuilder(32768);
            // SLGP_RAWPATH also gives us the original path of a missing target.
            int hr = ((IShellLinkW)shell).GetPath(buffer, buffer.Capacity, 0, 4);
            Marshal.ThrowExceptionForHR(hr);
            if (buffer.Length == 0) return null; // Non-filesystem shell item
            string target = Environment.ExpandEnvironmentVariables(buffer.ToString());
            return Path.IsPathFullyQualified(target) ? Path.GetFullPath(target) : null;
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    // Only the first method of the IShellLinkW vtable is needed.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig]
        int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint data, uint flags);
    }
}
