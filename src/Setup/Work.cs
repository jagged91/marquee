using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace Summa.Setup;

/// <summary>Something the player can do something about. Its text is shown as it is.</summary>
internal sealed class Trouble(string what) : Exception(what);

/// <summary>Puts Summa on this PC for one Windows user, and takes it off again. Needs no administrator.</summary>
internal static class Work
{
    public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    public static Stream? Payload => Assembly.GetExecutingAssembly().GetManifestResourceStream("payload");

    // ---------- where things go ----------
    /// <summary>For tests: a folder that stands in for the desktop, the Start menu and the data folder. The registry gets a name of its own.</summary>
    static readonly string? Test = Environment.GetEnvironmentVariable("SUMMA_TEST_SETUP");
    static string Known(Environment.SpecialFolder f) => Test is null ? Environment.GetFolderPath(f) : Path.Combine(Test, f.ToString());
    static string Local => Known(Environment.SpecialFolder.LocalApplicationData);
    /// <summary>What Summa was called before, newest first.</summary>
    static readonly string[] Former = ["Universal", "Marquee"];
    static string Key => KeyOf("Summa");
    static string KeyOf(string name) => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + name + (Test is null ? "" : ".Test." + Path.GetFileName(Test));
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Links = @"Software\Classes\";
    public static string Usual => Path.Combine(Local, "Programs", "Summa");
    static string StartMenu => Link(Environment.SpecialFolder.Programs, "Summa");
    static string Desktop => Link(Environment.SpecialFolder.DesktopDirectory, "Summa");
    static string Link(Environment.SpecialFolder f, string name) => Path.Combine(Known(f), name + ".lnk");
    static bool Has(string dir) => Former.Append("Summa").Any(n => File.Exists(Path.Combine(dir, n + ".exe")));

    /// <summary>The folder from last time, if Summa is still in it.</summary>
    public static string? Installed
    {
        get { foreach (var n in new[] { "Summa", "Universal" }) { using var k = Registry.CurrentUser.OpenSubKey(KeyOf(n)); if (k?.GetValue("InstallLocation") is string d && Has(d)) return d; } return null; }
    }
    /// <summary>Settings, library, saves, emulators and games. A PC that had Summa under an older name keeps that folder.</summary>
    public static string[] Data => [.. Former.Append("Summa").Select(n => Path.Combine(Local, n)).Where(d => Directory.Exists(d) && Theirs(d))];
    static bool Theirs(string dir) => new[] { "settings.json", "settings.json.bak", "library.json", "summa.log", "universal.log", "marquee.log" }.Any(f => File.Exists(Path.Combine(dir, f)));
    public static bool HasWebView => Test != null || new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser }.Any(h =>
    {
        using var root = RegistryKey.OpenBaseKey(h, RegistryView.Registry32); using var k = root.OpenSubKey((h == RegistryHive.LocalMachine ? @"SOFTWARE\" : @"Software\") + @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}");
        return k?.GetValue("pv") is string v && v.Length > 0 && v != "0.0.0.0";
    });
    /// <summary>A folder with other things in it gets one of its own inside, so removing Summa never touches them.</summary>
    public static string Into(string dir)
    {
        dir = Path.GetFullPath(dir).TrimEnd('\\');
        if (dir.Length < 3 || Path.GetPathRoot(dir)!.TrimEnd('\\') == dir) return Path.Combine(dir + "\\", "Summa");
        // Settings, saves and games live there. The program stays out of it.
        if (Former.Append("Summa").Select(n => Path.Combine(Local, n)).Concat([Local]).Any(d => dir.Equals(d, StringComparison.OrdinalIgnoreCase)) || Data.Any(d => Under(dir, d))) return Usual;
        return !Directory.Exists(dir) || Path.GetFileName(dir).Equals("Summa", StringComparison.OrdinalIgnoreCase) || Has(dir) || !Directory.EnumerateFileSystemEntries(dir).Any() ? dir : Path.Combine(dir, "Summa");
    }

    // ---------- installing ----------
    /// <summary>Everything is unpacked before the first file is replaced, and a failure puts the old ones back.</summary>
    public static void Install(string dir, bool desktop, Action<double> progress)
    {
        if (Environment.OSVersion.Version < new Version(10, 0, 19041)) throw new Trouble("Summa needs Windows 10 (2004) or newer.");
        string fresh = Path.Combine(dir, ".setup-new"), old = Path.Combine(dir, ".setup-old"); var moved = new List<string>(); var added = new List<string>();
        try { Directory.CreateDirectory(dir); Clear(fresh); Clear(old); } catch (UnauthorizedAccessException) { throw new Trouble("This folder can't be written to. Choose another one."); }
        Closed(dir); var before = Listed(dir);
        try
        {
            using (var z = new ZipArchive(Payload ?? throw new InvalidOperationException("no payload"), ZipArchiveMode.Read))
            {
                long all = z.Entries.Sum(e => e.Length), done = 0; var root = Path.GetPathRoot(dir)!;
                if (root.Length == 3 && new DriveInfo(root).AvailableFreeSpace < all * 2) throw new Trouble("There isn't enough free space on this drive.");
                foreach (var e in z.Entries.Where(e => e.Name.Length > 0))
                {
                    var to = Path.GetFullPath(Path.Combine(fresh, e.FullName)); if (!to.StartsWith(fresh + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(e.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!); e.ExtractToFile(to, true); done += e.Length; progress(.85 * done / Math.Max(1, all));
                }
            }
            var files = Directory.EnumerateFiles(fresh, "*", SearchOption.AllDirectories).Select(f => f.Substring(fresh.Length + 1)).ToList(); var n = 0;
            foreach (var f in files)
            {
                var to = Path.Combine(dir, f); if (File.Exists(to)) { Move(to, Path.Combine(old, f)); moved.Add(f); }
                added.Add(f); Move(Path.Combine(fresh, f), to); progress(.85 + .13 * ++n / files.Count);
            }
            foreach (var f in before.Except(files, StringComparer.OrdinalIgnoreCase)) if (File.Exists(Path.Combine(dir, f))) { Move(Path.Combine(dir, f), Path.Combine(old, f)); moved.Add(f); }
        }
        catch
        {
            foreach (var f in added) Quietly(() => File.Delete(Path.Combine(dir, f)));
            foreach (var f in moved) Quietly(() => Move(Path.Combine(old, f), Path.Combine(dir, f)));
            Quietly(() => Clear(fresh)); Quietly(() => Clear(old)); Quietly(() => Hollow(dir)); throw;
        }
        Quietly(() => Clear(fresh)); Quietly(() => Clear(old));
        var exe = Path.Combine(dir, "Summa.exe"); Shortcut(StartMenu, exe); if (desktop) Shortcut(Desktop, exe);
        Renamed(dir, exe);
        var remove = $"\"{Path.Combine(dir, "Uninstall.exe")}\"";
        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            foreach (var (name, value) in new[] { ("DisplayName", "Summa"), ("DisplayVersion", Version), ("Publisher", "Summa"), ("DisplayIcon", exe), ("InstallLocation", dir), ("UninstallString", remove), ("QuietUninstallString", remove + " /quiet"), ("URLInfoAbout", "https://github.com/jagged91/summa"), ("InstallDate", DateTime.Now.ToString("yyyyMMdd")) }) k.SetValue(name, value);
            k.SetValue("EstimatedSize", (int)(Listed(dir).Sum(f => new FileInfo(Path.Combine(dir, f)) is { Exists: true } i ? i.Length : 0) / 1024)); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
        }
        progress(1);
    }

    /// <summary>After an older name: one entry in Windows' list, one in the Start menu and, if there was one, one on the desktop.</summary>
    static void Renamed(string dir, string exe)
    {
        foreach (var n in Former)
        {
            bool Mine(string l) => Target(l) is { } t && Under(t, dir);
            if (Link(Environment.SpecialFolder.Programs, n) is var s && Mine(s)) Quietly(() => File.Delete(s));
            if (Link(Environment.SpecialFolder.DesktopDirectory, n) is var d && Mine(d)) Quietly(() => { Shortcut(Desktop, exe); File.Delete(d); });
            string? was; using (var k = Registry.CurrentUser.OpenSubKey(KeyOf(n))) was = k?.GetValue("InstallLocation") as string;
            if (was != null && was.TrimEnd('\\').Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) Registry.CurrentUser.DeleteSubKeyTree(KeyOf(n), false);
            if (Test != null) continue;
            using var run = Registry.CurrentUser.OpenSubKey(Run, true); if (run?.GetValue(n) is string c && c.IndexOf(dir + "\\", StringComparison.OrdinalIgnoreCase) >= 0) { run.SetValue("Summa", $"\"{exe}\""); run.DeleteValue(n, false); }
        }
    }

    // ---------- removing ----------
    public static void Remove(string dir, bool data, Action<double> progress)
    {
        if (!Has(dir) && !File.Exists(Path.Combine(dir, "files.txt"))) throw new Trouble("Summa isn't in this folder.");
        Closed(dir); var files = Listed(dir).Where(f => !f.Equals("Uninstall.exe", StringComparison.OrdinalIgnoreCase)).ToList(); var n = 0;
        foreach (var f in files) { var at = Path.Combine(dir, f); Retry(() => { if (File.Exists(at)) { File.SetAttributes(at, FileAttributes.Normal); File.Delete(at); } }); progress(.8 * ++n / files.Count); }
        PutAway(Path.Combine(dir, "Uninstall.exe")); Retry(() => File.Delete(Path.Combine(dir, "files.txt"))); Hollow(dir);
        foreach (var l in Former.Append("Summa").SelectMany(n => new[] { Link(Environment.SpecialFolder.Programs, n), Link(Environment.SpecialFolder.DesktopDirectory, n) })) if (Target(l) is { } t && Under(t, dir)) Quietly(() => File.Delete(l));
        if (Test is null)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Run, true)) foreach (var v in Former.Append("Summa")) if (k?.GetValue(v) is string s && s.IndexOf(dir + "\\", StringComparison.OrdinalIgnoreCase) >= 0) k.DeleteValue(v, false);
            foreach (var links in Former.Append("Summa").Select(n => Links + n.ToLowerInvariant()))
            {
                string? cmd; using (var k = Registry.CurrentUser.OpenSubKey(links + @"\shell\open\command")) cmd = k?.GetValue(null) as string;
                if (cmd?.IndexOf(dir + "\\", StringComparison.OrdinalIgnoreCase) >= 0) Registry.CurrentUser.DeleteSubKeyTree(links, false);
            }
        }
        Registry.CurrentUser.DeleteSubKeyTree(Key, false); progress(.85);
        if (data) foreach (var d in Data) Retry(() => Clear(d));
        progress(1);
    }

    /// <summary>The program that started this one can still be waiting for it. Windows won't delete it then, but does let it move, and it goes with the temp folder.</summary>
    static void PutAway(string exe)
    {
        if (!File.Exists(exe)) return;
        try { File.Delete(exe); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Move(exe, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "waiting.exe")); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & del /q \"{exe}\" & rd \"{Path.GetDirectoryName(exe)}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() }); }
        }
    }

    // ---------- small things ----------
    /// <summary>What belongs to Summa in there, going by the list that comes with every version.</summary>
    internal static List<string> Listed(string dir)
    {
        var f = Path.Combine(dir, "files.txt"); if (!File.Exists(f)) return [];
        return [.. File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l.Length > 0 && !Path.IsPathRooted(l) && Under(Path.GetFullPath(Path.Combine(dir, l)), dir))];
    }
    static bool Under(string path, string dir) => path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    /// <summary>Nothing is closed by force: a game or a download could be running through it.</summary>
    static void Closed(string dir)
    {
        var me = Process.GetCurrentProcess().Id;
        bool Open() => Process.GetProcesses().Any(p => { try { return p.Id != me && p.ProcessName is "Summa" or "Universal" or "Marquee" && Under(p.MainModule!.FileName, dir); } catch { return false; } });
        for (var i = 0; i < 12 && Open(); i++) Thread.Sleep(250);
        if (Open()) throw new Trouble("Summa is still open. Close it from its Power menu, then try again.");
    }
    static void Move(string from, string to) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); Retry(() => File.Move(from, to)); }
    static void Retry(Action a) { for (var i = 0; ; i++) try { a(); return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 20) { Thread.Sleep(200); } }
    static void Quietly(Action a) { try { a(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    static void Clear(string dir)
    {
        if (!Directory.Exists(dir)) return; var d = new DirectoryInfo(dir);
        // A folder that only points somewhere else loses the pointer, not what's there.
        if (d.Attributes.HasFlag(FileAttributes.ReparsePoint)) { d.Delete(); return; }
        foreach (var x in d.GetDirectories()) Clear(x.FullName);
        foreach (var x in d.GetFiles()) { if (x.Attributes.HasFlag(FileAttributes.ReadOnly)) x.Attributes = FileAttributes.Normal; x.Delete(); }
        d.Delete();
    }
    /// <summary>Removes the folder and those inside it, as long as they're empty.</summary>
    static void Hollow(string dir)
    {
        if (!Directory.Exists(dir)) return; foreach (var d in Directory.GetDirectories(dir)) if (!new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)) Hollow(d);
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Quietly(() => Directory.Delete(dir));
    }
    static dynamic Shell => Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"))!;
    static void Shortcut(string at, string exe) { Directory.CreateDirectory(Path.GetDirectoryName(at)!); var l = Shell.CreateShortcut(at); l.TargetPath = exe; l.WorkingDirectory = Path.GetDirectoryName(exe); l.Description = "Every game on this PC, from the couch"; l.Save(); }
    static string? Target(string lnk) => File.Exists(lnk) ? (string)Shell.CreateShortcut(lnk).TargetPath : null;
}
