using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SeatControl;

internal enum Shelf { Programs, Firefox, Folders }

internal static class LibraryLinks
{
    internal static readonly string[] Names = ["Programme", "Firefox", "Ordner"];

    public static bool Reserved(string name) => Names.Contains(name, StringComparer.OrdinalIgnoreCase);
    public static string DirectoryFor(string root, Shelf shelf)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, Names[(int)shelf]));
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Bitte für die Ablage einen normalen Unterordner verwenden.");
        return dir.FullName;
    }

    public static bool Web(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var u)
        && u.Scheme is "http" or "https" && u.Host.Length > 0;

    private static string NewPath(string root, Shelf shelf, string name, string extension)
    {
        name = name.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
            throw new ArgumentException("Bitte einen gültigen Dateinamen eingeben.");
        var file = Path.Combine(DirectoryFor(root, shelf), name + extension);
        if (File.Exists(file)) throw new IOException($"„{name}“ ist bereits vorhanden.");
        return file;
    }

    public static void Bookmark(string root, string name, string address)
    {
        if (!Web(address) || address.IndexOfAny(['\r','\n','\0']) >= 0)
            throw new ArgumentException("Bitte eine HTTP- oder HTTPS-Adresse eingeben.");
        using var output = new StreamWriter(new FileStream(NewPath(root, Shelf.Firefox, name, ".url"),
            FileMode.CreateNew, FileAccess.Write));
        output.WriteLine("[InternetShortcut]");
        output.WriteLine("URL=" + new Uri(address).AbsoluteUri);
    }

    public static Shelf Import(string root, string path)
    {
        if (Shortcuts.Supported(path))
        {
            Tool tool = Shortcuts.Parse(path);
            var dest = NewPath(root, tool.Kind, Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
            File.Copy(path, dest, false);
            return tool.Kind;
        }

        bool directory = Directory.Exists(path);
        if (!directory && (!File.Exists(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Bitte Ordner, EXE, LNK oder URL wählen.");
        Shelf shelf = directory ? Shelf.Folders : Shelf.Programs;
        string name = directory ? new DirectoryInfo(path).Name : Path.GetFileNameWithoutExtension(path);
        if (name.Contains(':')) name = "Laufwerk " + name[0];
        string file = NewPath(root, shelf, name, ".lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        try
        {
            dynamic link = shell.CreateShortcut(file);
            try
            {
                link.TargetPath = path;
                if (!directory) link.WorkingDirectory = Path.GetDirectoryName(path);
                link.Save();
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
        return shelf;
    }

    public static string Firefox()
    {
        const string key = @"\Software\Microsoft\Windows\CurrentVersion\App Paths\firefox.exe";
        foreach (string hive in new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" })
        {
            string? path = (Registry.GetValue(hive + key, "", null) as string)?.Trim('"');
            if (path != null && Path.IsPathFullyQualified(path) && File.Exists(path)) return path;
        }
        foreach (var dir in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.LocalApplicationData })
        {
            string file = Path.Combine(Environment.GetFolderPath(dir), "Mozilla Firefox", "firefox.exe");
            if (Path.IsPathFullyQualified(file) && File.Exists(file)) return file;
        }
        throw new FileNotFoundException("Firefox wurde nicht gefunden. Bitte die Firefox-Installation prüfen.");
    }

    public static ProcessStartInfo BrowserStart(string exe, string url)
    {
        if (!Web(url)) throw new InvalidDataException("Ungültige Webadresse.");
        return new ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { "-new-tab", url } };
    }
}
