using System.Diagnostics;
using System.IO;
using System.IO.Compression;

namespace Summa.Core;

/// <summary>Backups of what can't be found again by scanning, and swapping in a new version of Summa.</summary>
internal static class Upkeep
{
    static readonly string[] Files = ["library.json", "settings.json", "meta.json", "installed.json", "sessions.json", "attic.json"];
    const int Keep = 7;
    static string Folder(Settings s) => string.IsNullOrWhiteSpace(s.BackupFolder) ? Path.Combine(Paths.Data, "backups") : s.BackupFolder;
    public static List<FileInfo> List(Settings s) => Directory.Exists(Folder(s)) ? [.. new DirectoryInfo(Folder(s)).GetFiles("*.zip").Where(f => System.Text.RegularExpressions.Regex.IsMatch(f.Name, @"^(summa|universal|marquee)-\d{8}-\d{6}\.zip$")).OrderByDescending(f => f.Name[^19..])] : [];

    public static string Backup(Settings s)
    {
        var dir = Folder(s); Directory.CreateDirectory(dir); var f = Path.Combine(dir, $"summa-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        using (var z = ZipFile.Open(f + ".part", ZipArchiveMode.Create))
        {
            foreach (var n in Files) if (File.Exists(Path.Combine(Paths.Data, n))) z.CreateEntryFromFile(Path.Combine(Paths.Data, n), n);
            if (Directory.Exists(Paths.Art)) { if (File.Exists(Path.Combine(Paths.Art, "index.json"))) z.CreateEntryFromFile(Path.Combine(Paths.Art, "index.json"), "art/index.json"); foreach (var p in Directory.EnumerateFiles(Paths.Art, "*-own-*", SearchOption.AllDirectories)) z.CreateEntryFromFile(p, "art/" + Path.GetRelativePath(Paths.Art, p).Replace('\\', '/')); }
        }
        File.Move(f + ".part", f); foreach (var old in List(s).Skip(Keep)) old.Delete(); Log.Info("backup " + f); return f;
    }
    public static void BackupIfDue(Settings s)
    {
        var every = s.Backup switch { "daily" => 1, "weekly" => 7, _ => 0 }; if (every == 0 || !File.Exists(Path.Combine(Paths.Data, "library.json"))) return;
        if (List(s).FirstOrDefault() is { } last && last.LastWriteTime > DateTime.Now.AddDays(-every)) return;
        try { Backup(s); } catch (Exception e) { Log.Error("backup", e); }
    }

    static string Waiting => Path.Combine(Paths.Data, "restore.zip");
    /// <summary>Restoring happens on the next start, before anything has read the files it replaces.</summary>
    public static void PlanRestore(Settings s, string name) { var f = List(s).FirstOrDefault(x => x.Name == name) ?? throw new IOException("That backup isn't there any more."); f.CopyTo(Waiting, true); }
    public static void RestoreIfPlanned()
    {
        if (!File.Exists(Waiting)) return;
        try
        {
            using (var z = ZipFile.OpenRead(Waiting))
            {
                var root = Path.GetFullPath(Paths.Data).TrimEnd('\\') + "\\";
                foreach (var e in z.Entries)
                {
                    if (!Files.Contains(e.FullName) && !e.FullName.StartsWith("art/")) continue; var to = Path.GetFullPath(Path.Combine(Paths.Data, e.FullName)); if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase) || e.Name.Length == 0) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!); e.ExtractToFile(to, true); if (File.Exists(to + ".bak")) File.Delete(to + ".bak");
                }
            }
            Log.Info("restored a backup");
        }
        catch (Exception e) { Log.Error("restore", e); }
        finally { try { File.Delete(Waiting); } catch { } }
    }

    // ---------- updating ----------
    /// <summary>Runs from the new version's folder: waits for the old one to close, puts the new files in its place and starts it.</summary>
    public static void FinishUpdate(string target)
    {
        var from = AppContext.BaseDirectory.TrimEnd('\\'); var keep = Path.Combine(Paths.Cache, "update", "old"); var moved = new List<(string From, string To)>();
        // What the last version brought and this one no longer has. Only known when both came with a list.
        string[] dropped = File.Exists(Path.Combine(from, "files.txt")) ? [.. Listed(target).Except(Listed(from), StringComparer.OrdinalIgnoreCase)] : [];
        try
        {
            if (Directory.Exists(keep)) Directory.Delete(keep, true);
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(from, f); var to = Path.Combine(target, rel);
                if (File.Exists(to)) { var k = Path.Combine(keep, rel); Directory.CreateDirectory(Path.GetDirectoryName(k)!); Retry(() => File.Move(to, k, true)); moved.Add((k, to)); }
                Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(f, to, true);
            }
            // Left over from before the new names. Marquee.exe and Universal.exe themselves stay, for shortcuts that point at them.
            // The playnite folder held the program that ran add-ons, up to 0.8.0.
            var helper = Path.Combine(target, "playnite"); if (Directory.Exists(Path.Combine(from, "playnite")) || !Directory.Exists(helper) || !Paths.Former.Any(n => File.Exists(Path.Combine(helper, n + ".Playnite.exe")))) helper = null;
            string[] parts = helper is null ? [] : [.. Directory.EnumerateFiles(helper, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(target, f))];
            foreach (var n in parts.Concat(dropped).Concat(["Marquee.dll", "Marquee.deps.json", "Marquee.runtimeconfig.json", "Marquee.pdb", "Universal.deps.json", "Universal.runtimeconfig.json", "Universal.pdb"])) if (Path.Combine(target, n) is var gone && File.Exists(gone)) { var k = Path.Combine(keep, n); Directory.CreateDirectory(Path.GetDirectoryName(k)!); Retry(() => File.Move(gone, k, true)); moved.Add((k, gone)); }
            Log.Info("updated " + target);
        }
        catch (Exception e)
        {
            Log.Error("update, putting the old version back", e);
            foreach (var (k, to) in moved) try { File.Move(k, to, true); } catch (Exception x) { Log.Error("rollback " + to, x); }
        }
        Process.Start(new ProcessStartInfo(Path.Combine(target, File.Exists(Path.Combine(target, "Summa.dll")) ? "Summa.exe" : "Universal.exe"), Paths.DataArg + "--updated") { UseShellExecute = true, WorkingDirectory = target });
    }
    /// <summary>The files that came with the Summa in that folder. Nothing outside it, whatever the list says.</summary>
    internal static List<string> Listed(string dir)
    {
        var f = Path.Combine(dir, "files.txt"); return File.Exists(f) ? [.. File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l.Length > 0 && !Path.IsPathRooted(l) && Util.Under(Path.GetFullPath(Path.Combine(dir, l)), dir))] : [];
    }
    /// <summary>Windows' list of apps shows the version that setup put there. After an update it's told the new one.</summary>
    public static void TellWindows(string version)
    {
        try
        {
            foreach (var n in new[] { "Summa", "Universal" })
            {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + n, true);
            if (k?.GetValue("InstallLocation") is string d && d.TrimEnd('\\').Equals(Paths.App.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && k.GetValue("DisplayVersion") as string != version) { k.SetValue("DisplayVersion", version); k.SetValue("DisplayName", "Summa"); k.SetValue("Publisher", "Summa"); }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Warn("version in Windows' list: " + e.Message); }
    }
    /// <summary>The unpacked new version and the old one it replaced. Reaching this point means the new one starts.</summary>
    public static void Tidy()
    {
        var d = Path.Combine(Paths.Cache, "update"); if (!Directory.Exists(d) || AppContext.BaseDirectory.StartsWith(d, StringComparison.OrdinalIgnoreCase)) return;
        try { Directory.Delete(d, true); Log.Info("cleared the last update's files"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("clearing the last update: " + e.Message); }
    }
    static void Retry(Action a) { for (var i = 0; ; i++) try { a(); return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 40) { Thread.Sleep(250); } }
    public static bool CanWrite(string dir) { try { var f = Path.Combine(dir, ".summa-write-test"); File.WriteAllText(f, ""); File.Delete(f); return true; } catch { return false; } }

    /// <summary>The log and a summary, for a bug report. No game list and no account names.</summary>
    public static string Report(string version, Settings s)
    {
        var to = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"summa-report-{DateTime.Now:yyyyMMdd-HHmm}.zip"); var user = Environment.UserName; if (File.Exists(to)) File.Delete(to);
        using var z = ZipFile.Open(to, ZipArchiveMode.Create);
        void Text(string n, string t) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(t.Replace($@"\Users\{user}", @"\Users\you", StringComparison.OrdinalIgnoreCase)); }
        foreach (var n in new[] { "summa.log", "summa.log.old", "universal.log", "marquee.log" }) if (File.Exists(Path.Combine(Paths.Data, n))) { using var r = new StreamReader(new FileStream(Path.Combine(Paths.Data, n), FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); Text(n, r.ReadToEnd()); }
        Text("summary.txt", $"Summa {version}\nWindows {Environment.OSVersion.Version}\n.NET {Environment.Version}\nScreens {System.Windows.SystemParameters.PrimaryScreenWidth}x{System.Windows.SystemParameters.PrimaryScreenHeight}\nTheme {s.Theme}\n");
        return to;
    }
}
