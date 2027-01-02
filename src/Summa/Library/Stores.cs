using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Summa.Core;
using Microsoft.Win32;

namespace Summa.Library;

/// <summary>Reads what each store says is installed. Every importer is independent: one failing never blocks the rest.</summary>
internal static class Stores
{
    public static readonly string[] Names = ["steam", "epic", "gog", "ea", "ubisoft", "battlenet", "xbox", "rockstar", "amazon", "itch", "humble", "riot", "legacy"];
    /// <param name="only">Leaves out the Start menu, which isn't a store.</param>
    public static List<Entry> All(bool only = false)
    {
        var all = new List<Entry>();
        foreach (var (n, f) in new (string, Func<IEnumerable<Entry>>)[] { ("steam", Steam), ("epic", Epic), ("gog", Gog), ("ea", Ea), ("ubisoft", Ubisoft), ("battlenet", BattleNet), ("rockstar", Rockstar), ("riot", () => Riot(RiotDir)), ("legacy", Legacy), ("xbox", XboxGames), ("apps", Packages), ("direct", Store.Direct.Installed), ("startmenu", StartMenu) })
            if (!only || n != "startmenu") try { var l = f().ToList(); if (!only) Log.Info($"importer {n}: {l.Count}"); all.AddRange(l); }
            catch (Exception e) { Log.Error("importer " + n, e); }
        return all;
    }

    static string? Reg(RegistryHive h, string key, string val, RegistryView v = RegistryView.Registry32)
    {
        using var b = RegistryKey.OpenBaseKey(h, v); using var k = b.OpenSubKey(key); return k?.GetValue(val)?.ToString();
    }
    static IEnumerable<(string Name, RegistryKey Key)> Subs(RegistryHive h, string key, RegistryView v = RegistryView.Registry32)
    {
        using var b = RegistryKey.OpenBaseKey(h, v); using var k = b.OpenSubKey(key); if (k is null) yield break;
        foreach (var n in k.GetSubKeyNames()) { using var s = k.OpenSubKey(n); if (s != null) yield return (n, s); }
    }

    // ---------- Steam ----------
    public static string? SteamDir => Reg(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath", RegistryView.Default) is { } p ? Util.Norm(p) : null;
    public static List<string> SteamLibraries()
    {
        if (SteamDir is not { } dir) return [];
        var vdf = Path.Combine(dir, "steamapps", "libraryfolders.vdf"); var libs = new List<string> { dir };
        if (File.Exists(vdf)) libs.AddRange(Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"").Select(m => Util.Norm(m.Groups[1].Value.Replace(@"\\", @"\"))));
        return [.. libs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)];
    }
    static readonly string[] SteamNotGames = ["Steamworks Common", "Proton ", "Steam Linux Runtime", "SteamVR", "Steam Controller Configs", "Ubisoft Connect Services"];
    internal static bool NotAGame(string name) => SteamNotGames.Any(name.StartsWith);
    /// <summary>Steam's state bits: 4 is fully installed. 64 means only files another game shares are here, so Play would open Steam's install window.</summary>
    internal static bool Installed(long flags) => (flags & 4) != 0 && (flags & 64) == 0;
    static IEnumerable<Entry> Steam()
    {
        foreach (var lib in SteamLibraries())
        {
            var apps = Path.Combine(lib, "steamapps"); if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                string t; try { t = File.ReadAllText(acf); } catch { continue; }
                string? V(string k) => Regex.Match(t, $"\"{k}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;
                if (V("appid") is not { } id || V("name") is not { Length: > 0 } name || NotAGame(name)) continue;
                var dir = Path.Combine(apps, "common", V("installdir") ?? "");
                if ((long.TryParse(V("StateFlags"), out var fl) && !Installed(fl)) || !Directory.Exists(dir)) continue;
                yield return new Entry { Id = Util.Hash("steam:" + id), Name = Trim(name), Kind = name.Contains("Lossless Scaling") || name.Contains("Wallpaper Engine") ? Kind.App : Kind.Game, Source = "steam", SteamAppId = id, InstallDir = dir, Unplayed = V("LastPlayed") == "0" ? File.GetCreationTime(acf) : null, Size = long.TryParse(V("SizeOnDisk"), out var sz) ? sz : 0, UninstallUri = "steam://uninstall/" + id, Launch = new() { Type = "uri", Target = "steam://rungameid/" + id } };
            }
        }
    }

    // ---------- Epic ----------
    static IEnumerable<Entry> Epic()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
        {
            JsonElement j; try { j = JsonDocument.Parse(File.ReadAllText(f)).RootElement; } catch { continue; }
            string S(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            var loc = Util.Norm(S("InstallLocation")); var app = S("AppName");
            if (app.Length == 0 || S("LaunchExecutable").Length == 0 || !Directory.Exists(loc) || (S("MainGameAppName") is { Length: > 0 } main && main != app)) continue;
            var epic = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(S("CatalogNamespace") + ":" + S("CatalogItemId") + ":" + app)}";
            yield return new Entry { Id = Util.Hash("epic:" + app), Size = j.TryGetProperty("InstallSize", out var es) && es.ValueKind == JsonValueKind.Number ? es.GetInt64() : 0, UninstallUri = epic + "?action=uninstall", Name = Trim(S("DisplayName")), Kind = Kind.Game, Source = "epic", InstallDir = loc, Launch = new() { Type = "uri", Target = epic + "?action=launch&silent=true" } };
        }
    }

    static IEnumerable<Entry> Gog()
    {
        foreach (var (id, k) in Subs(RegistryHive.LocalMachine, @"SOFTWARE\GOG.com\Games"))
        {
            if (k.GetValue("dependsOn")?.ToString() is { Length: > 0 }) continue;
            var exe = Util.Norm(k.GetValue("exe")?.ToString() ?? ""); var dir = Util.Norm(k.GetValue("path")?.ToString() ?? "");
            if (!File.Exists(exe)) continue;
            yield return new Entry { Id = Util.Hash("gog:" + id), Name = Trim(k.GetValue("gameName")?.ToString() ?? Titles.FromFolder(Path.GetFileName(dir))), Kind = Kind.Game, Source = "gog", InstallDir = dir, Launch = new() { Target = exe, Args = k.GetValue("launchParam")?.ToString(), Cwd = k.GetValue("workingDir")?.ToString() is { Length: > 0 } w ? w : dir } };
        }
    }

    static IEnumerable<Entry> Ea()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { @"SOFTWARE\EA Games", @"SOFTWARE\Electronic Arts", @"SOFTWARE\Origin Games" })
            foreach (var (n, k) in Subs(RegistryHive.LocalMachine, root).Concat(Subs(RegistryHive.LocalMachine, root, RegistryView.Registry64)))
            {
                var dir = Util.Norm(k.GetValue("Install Dir")?.ToString() ?? k.GetValue("InstallDir")?.ToString() ?? "");
                if (dir.Length < 4 || !Directory.Exists(dir) || !seen.Add(dir)) continue;
                var data = Path.Combine(dir, "__Installer", "installerdata.xml"); if (!File.Exists(data)) continue;
                XDocument x; try { x = XDocument.Load(data); } catch { continue; }
                var title = x.Descendants("gameTitle").FirstOrDefault(e => (string?)e.Attribute("locale") == "en_US")?.Value ?? x.Descendants("title").FirstOrDefault()?.Value ?? k.GetValue("DisplayName")?.ToString() ?? n;
                var exe = x.Descendants("launcher").Where(l => (string?)l.Element("trial") != "1").Select(l => l.Element("filePath")?.Value).Where(p => p != null).Select(p => Path.Combine(dir, p![(p!.IndexOf(']') + 1)..].TrimStart('\\'))).FirstOrDefault(File.Exists);
                if (exe is null) continue;
                yield return new Entry { Id = Util.Hash("ea:" + dir), Name = Trim(title), Kind = Kind.Game, Source = "ea", InstallDir = dir, Launch = new() { Target = exe, Cwd = Path.GetDirectoryName(exe) } };
            }
    }

    static IEnumerable<Entry> Ubisoft()
    {
        foreach (var (id, k) in Subs(RegistryHive.LocalMachine, @"SOFTWARE\Ubisoft\Launcher\Installs"))
        {
            var dir = Util.Norm(k.GetValue("InstallDir")?.ToString() ?? ""); if (dir.Length < 4 || !Directory.Exists(dir)) continue;
            var name = Reg(RegistryHive.LocalMachine, $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Uplay Install {id}", "DisplayName") ?? Titles.FromFolder(Path.GetFileName(dir));
            yield return new Entry { Id = Util.Hash("ubisoft:" + id), Name = Trim(name), Kind = Kind.Game, Source = "ubisoft", InstallDir = dir, UninstallUri = "uplay://uninstall/" + id, Launch = new() { Type = "uri", Target = $"uplay://launch/{id}/0" } };
        }
    }

    static IEnumerable<Entry> BattleNet()
    {
        foreach (var (_, k) in Subs(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
        {
            if (k.GetValue("UninstallString")?.ToString() is not { } u || !u.Contains("Battle.net", StringComparison.OrdinalIgnoreCase) || !u.Contains("--uid=")) continue;
            var dir = Util.Norm(k.GetValue("InstallLocation")?.ToString() ?? ""); var name = k.GetValue("DisplayName")?.ToString() ?? "";
            var icon = Util.Norm((k.GetValue("DisplayIcon")?.ToString() ?? "").Split(',')[0]);
            if (!Directory.Exists(dir) || name is "Battle.net" or "") continue;
            if (File.Exists(icon)) yield return new Entry { Id = Util.Hash("bnet:" + dir), Name = Trim(name), Kind = Kind.Game, Source = "battlenet", InstallDir = dir, Launch = new() { Target = icon, Cwd = dir } };
        }
    }

    static IEnumerable<(string Name, RegistryKey Key)> Installs()
    {
        const string u = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        return Subs(RegistryHive.LocalMachine, u).Concat(Subs(RegistryHive.LocalMachine, u, RegistryView.Registry64)).Concat(Subs(RegistryHive.CurrentUser, u, RegistryView.Default));
    }
    /// <summary>A program Windows lists as installed, by the start of its name.</summary>
    public static string? Installed(string name, string exe)
    {
        foreach (var (_, k) in Installs()) if (k.GetValue("DisplayName")?.ToString()?.StartsWith(name, StringComparison.OrdinalIgnoreCase) == true) foreach (var d in new[] { k.GetValue("InstallLocation")?.ToString(), Path.GetDirectoryName((k.GetValue("DisplayIcon")?.ToString() ?? "").Split(',')[0].Trim('"')) }) if (d is { Length: > 3 } && File.Exists(Path.Combine(d, exe))) return Path.Combine(d, exe);
        return null;
    }
    static IEnumerable<Entry> Rockstar()
    {
        var seen = new HashSet<string>();
        foreach (var (_, k) in Installs())
        {
            var m = Regex.Match(k.GetValue("UninstallString")?.ToString() ?? "", """^"?(.*?Rockstar Games\\Launcher\\Launcher\.exe)"?.*-uninstall=(\w+)""", RegexOptions.IgnoreCase); if (!m.Success || m.Groups[2].Value.Equals("launcher", StringComparison.OrdinalIgnoreCase) || !seen.Add(m.Groups[2].Value)) continue;
            var dir = Util.Norm(k.GetValue("InstallLocation")?.ToString() ?? ""); var name = k.GetValue("DisplayName")?.ToString() ?? ""; if (dir.Length < 4 || name.Length == 0 || !Directory.Exists(dir) || !File.Exists(m.Groups[1].Value)) continue;
            yield return new Entry { Id = Util.Hash("rockstar:" + m.Groups[2].Value), Name = Trim(name), Kind = Kind.Game, Source = "rockstar", InstallDir = dir, Launch = new() { Target = m.Groups[1].Value, Args = $"-launchTitleInFolder \"{dir}\"" } };
        }
    }
    // ---------- Riot ----------
    static string RiotDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games");
    static readonly Dictionary<string, string> RiotGames = new() { ["valorant"] = "VALORANT", ["league_of_legends"] = "League of Legends", ["bacon"] = "Legends of Runeterra", ["lion"] = "2XKO" };
    /// <summary>The client that starts every Riot game.</summary>
    public static string? RiotClient(string? dir = null)
    {
        var f = Path.Combine(dir ?? RiotDir, "RiotClientInstalls.json"); if (!File.Exists(f)) return null;
        try { using var d = JsonDocument.Parse(File.ReadAllText(f)); foreach (var k in new[] { "rc_live", "rc_default" }) if (d.RootElement.TryGetProperty(k, out var v) && v.GetString() is { } p && File.Exists(p)) return p.Replace('/', '\\'); } catch (Exception e) when (e is JsonException or IOException) { }
        return null;
    }
    internal static IEnumerable<Entry> Riot(string root)
    {
        var meta = Path.Combine(root, "Metadata"); if (RiotClient(root) is not { } client || !Directory.Exists(meta)) yield break;
        foreach (var d in Directory.EnumerateDirectories(meta))
        {
            var id = Path.GetFileName(d); var dot = id.LastIndexOf('.'); if (dot < 1 || !RiotGames.TryGetValue(id[..dot], out var name)) continue; var line = id[(dot + 1)..]; if (!Regex.IsMatch(line, "^[a-z0-9_-]+$")) continue;
            if (Directory.EnumerateFiles(d, "*.product_settings.yaml").FirstOrDefault() is not { } f || Regex.Match(File.ReadAllText(f), @"^\s*product_install_full_path:\s*""?(.+?)""?\s*$", RegexOptions.Multiline) is not { Success: true } m) continue;
            var dir = Util.Norm(m.Groups[1].Value.Replace('/', '\\')); if (dir.Length < 4 || !Directory.Exists(dir)) continue;
            yield return new Entry { Id = Util.Hash("riot:" + id), Name = line == "live" ? name : $"{name} ({line.ToUpperInvariant()})", Kind = Kind.Game, Source = "riot", InstallDir = dir, Launch = new() { Target = client, Args = $"--launch-product={id[..dot]} --launch-patchline={line}" } };
        }
    }
    // ---------- Legacy Games ----------
    static IEnumerable<Entry> Legacy()
    {
        foreach (var (_, k) in Subs(RegistryHive.CurrentUser, @"Software\Legacy Games", RegistryView.Default))
        {
            var dir = Util.Norm(k.GetValue("InstDir")?.ToString() ?? ""); var exe = k.GetValue("GameExe")?.ToString() ?? ""; var name = k.GetValue("ProductName")?.ToString() ?? ""; if (dir.Length < 4 || exe.Length == 0 || name.Length == 0 || !File.Exists(Path.Combine(dir, exe))) continue;
            yield return new Entry { Id = LegacyId(k.GetValue("InstallerUUID")?.ToString() ?? name), Name = Trim(name), Kind = Kind.Game, Source = "legacy", InstallDir = dir, Launch = new() { Target = Path.Combine(dir, exe), Cwd = dir } };
        }
    }
    internal static string LegacyId(string uuid) => Util.Hash("legacy:" + uuid.Trim('{', '}').ToLowerInvariant());
    /// <summary>The program's own uninstaller, as Windows lists it.</summary>
    public static string? Uninstaller(Entry e)
    {
        if (e.UninstallUri != null) return e.UninstallUri; if (e.Launch.Type == "aumid") return "ms-settings:appsfeatures"; if (e.InstallDir is not { Length: > 4 } dir) return null;
        foreach (var (_, k) in Installs()) if (k.GetValue("UninstallString")?.ToString() is { Length: > 0 } u && Util.Norm(k.GetValue("InstallLocation")?.ToString() ?? "") is { Length: > 4 } at && at.Equals(Util.Norm(dir), StringComparison.OrdinalIgnoreCase)) return u;
        return null;
    }

    /// <summary>Setups that leave the folder out still say where their icon or their uninstaller is.</summary>
    internal static string FolderOf(string place, string icon, string remove)
    {
        place = place.Trim().Trim('"'); if (place.Length > 3) return place;
        foreach (var s in new[] { icon, remove }) if (Regex.Match(s.Trim(), "^\"?([a-z]:\\\\[^\"]+?\\.(exe|ico))", RegexOptions.IgnoreCase) is { Success: true } m) return Path.GetDirectoryName(m.Groups[1].Value) ?? "";
        return "";
    }
    /// <summary>The folders Windows lists as holding installed programs. What's there after a setup and wasn't before is what it installed.</summary>
    public static HashSet<string> InstalledIn()
    {
        var l = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, k) in Installs())
        {
            string V(string n) => k.GetValue(n)?.ToString() ?? ""; var at = Util.Norm(FolderOf(V("InstallLocation"), V("DisplayIcon"), V("UninstallString"))); if (at.Length > 4 && !new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86 }.Any(f => Util.Under(at, Environment.GetFolderPath(f)))) l.Add(at);
        }
        return l;
    }

    // ---------- Microsoft Store / Xbox ----------
    /// <summary>Xbox app installs keep a readable MicrosoftGame.config next to the game, even where WindowsApps itself is locked down.</summary>
    static IEnumerable<Entry> XboxGames()
    {
        var families = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in new global::Windows.Management.Deployment.PackageManager().FindPackagesForUser("")) families[p.Id.Name] = p.Id.FamilyName;
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var root = Path.Combine(d.RootDirectory.FullName, "XboxGames"); if (!Directory.Exists(root)) continue;
            foreach (var g in Directory.EnumerateDirectories(root))
            {
                var dir = Path.Combine(g, "Content"); var cfg = Path.Combine(dir, "MicrosoftGame.config"); if (!File.Exists(cfg)) continue;
                XElement x; try { x = XDocument.Load(cfg).Root!; } catch { continue; }
                if (x.Element("Identity")?.Attribute("Name")?.Value is not { } id || !families.TryGetValue(id, out var family)) continue; // files left over from an uninstalled game
                if (x.Descendants("Executable").Select(e => e.Attribute("Id")?.Value).FirstOrDefault(v => v != null) is not { } app) continue;
                var vis = x.Element("ShellVisuals"); var name = vis?.Attribute("DefaultDisplayName")?.Value; if (name is null || name.StartsWith("ms-resource")) name = Path.GetFileName(g).Replace("- ", ": ");
                var logo = (vis?.Attribute("Square480x480Logo") ?? vis?.Attribute("Square150x150Logo"))?.Value is { } l && File.Exists(Path.Combine(dir, l)) ? Path.Combine(dir, l) : null;
                yield return new Entry { Id = Util.Hash("appx:" + family), Name = Trim(name), Kind = Kind.Game, Source = "xbox", InstallDir = dir, LocalArt = logo, Launch = new() { Type = "aumid", Target = $"{family}!{app}" } };
            }
        }
    }

    static readonly string[] SkipPackages = ["Microsoft.Windows.", "Microsoft.AAD", "Microsoft.Win32WebViewHost", "Microsoft.XboxIdentityProvider", "Microsoft.XboxGameCallableUI", "Microsoft.XboxSpeech", "Microsoft.UI.", "Microsoft.VCLibs", "Microsoft.NET.", "Microsoft.Services.", "windows.immersivecontrolpanel", "MicrosoftWindows.", "Microsoft.LockApp", "Microsoft.ECApp", "Microsoft.AsyncText", "Microsoft.CredDialogHost", "Microsoft.BioEnrollment", "Microsoft.AccountsControl", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "NcsiUwpApp", "Windows.CBSPreview", "Windows.PrintDialog", "Microsoft.WidgetsPlatformRuntime", "Microsoft.StartExperiencesApp", "Microsoft.ApplicationCompatibility", "Microsoft.WindowsFeedbackHub", "Microsoft.GetHelp", "Microsoft.SecHealthUI", "Microsoft.XboxGamingOverlay", "Microsoft.YourPhone"];
    static IEnumerable<Entry> Packages()
    {
        var pm = new global::Windows.Management.Deployment.PackageManager();
        foreach (var p in pm.FindPackagesForUser(""))
        {
            Entry? e = null;
            try
            {
                if (p.IsFramework || p.IsResourcePackage || p.IsBundle || SkipPackages.Any(s => p.Id.Name.StartsWith(s, StringComparison.OrdinalIgnoreCase))) continue;
                var dir = p.InstalledLocation?.Path; if (dir is null || !Directory.Exists(dir)) continue;
                var app = p.GetAppListEntries().FirstOrDefault(); if (app is null) continue;
                var name = app.DisplayInfo.DisplayName; if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource")) name = p.DisplayName;
                var isGame = File.Exists(Path.Combine(dir, "MicrosoftGame.config")) || Directory.EnumerateFiles(dir, "UnityPlayer.dll").Any();
                if (p.Id.Name is "Microsoft.GamingApp" or "Microsoft.XboxApp") isGame = false;
                var logo = p.Logo?.IsFile == true ? BestLogo(p.Logo.LocalPath) : null;
                e = new Entry
                {
                    Id = Util.Hash("appx:" + p.Id.FamilyName), Name = Trim(name), Kind = isGame ? Kind.Game : p.Id.Name is "Microsoft.GamingApp" or "Microsoft.WindowsStore" ? Kind.Launcher : Kind.App,
                    Source = isGame ? "xbox" : "msstore", InstallDir = XboxRoot(dir), LocalArt = logo, Launch = new() { Type = "aumid", Target = app.AppUserModelId },
                };
            }
            catch { }
            if (e != null) yield return e;
        }
    }
    static string XboxRoot(string dir)
    {
        try { return new DirectoryInfo(dir).ResolveLinkTarget(true)?.FullName ?? dir; } catch { return dir; }
    }
    static string? BestLogo(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path)!; var stem = Path.GetFileNameWithoutExtension(path).Split('.')[0];
            return Directory.EnumerateFiles(dir, stem + "*.png").Where(f => !f.Contains("contrast-", StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault() ?? (File.Exists(path) ? path : null);
        }
        catch { return null; }
    }

    // ---------- Start menu ----------
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink;
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, nint fd, uint f);
        void GetIDList(out nint p); void SetIDList(nint p);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
    }
    public static (string Target, string Args, string Cwd)? Shortcut(string lnk)
    {
        try
        {
            var l = (IShellLinkW)new ShellLink(); ((IPersistFile)l).Load(lnk, 0);
            StringBuilder t = new(1024), a = new(2048), c = new(1024);
            l.GetPath(t, t.Capacity, 0, 0); l.GetArguments(a, a.Capacity); l.GetWorkingDirectory(c, c.Capacity);
            return (Environment.ExpandEnvironmentVariables(t.ToString()), a.ToString(), Environment.ExpandEnvironmentVariables(c.ToString()));
        }
        catch { return null; }
    }
    static readonly Regex SkipLink = new(@"\b(uninstall(er)?|updater?|error reporter|diagnostics|settings|reset preferences.*|skinned|private browsing|readme|manual|help|website|web site|documentation|docs|license|release notes|what's new|support|faq|changelog|home ?page|module docs|safe mode|repair|diagnostic|verifier|command prompt|powershell|native tools|debuggable|sdk|samples?)\b", RegexOptions.IgnoreCase);
    /// <summary>Developer and hardware utilities: kept, but not on the shelf next to Spotify.</summary>
    static readonly Regex Utility = new(@"^(git (bash|cmd|gui)|idle\b|python|msys2|visual studio installer|windows app cert|node\.js|7-zip|rivatuner|desktop overlay host|logi download|gigabyte|x-fse|windows media player legacy)", RegexOptions.IgnoreCase);
    static IEnumerable<Entry> StartMenu()
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var root in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.DesktopDirectory }.Select(Environment.GetFolderPath).Where(Directory.Exists))
            foreach (var f in Directory.EnumerateFiles(root, "*.*", new EnumerationOptions { RecurseSubdirectories = !root.Contains("Desktop"), IgnoreInaccessible = true }))
            {
                var name = Path.GetFileNameWithoutExtension(f);
                if (SkipLink.IsMatch(name)) continue;
                if (f.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                {
                    // Steam and Epic drop .url shortcuts; those games are already imported properly.
                    continue;
                }
                if (!f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || Shortcut(f) is not { } s) continue;
                if (!s.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(s.Target) || Util.Under(s.Target, win)) continue;
                yield return new Entry { Id = Util.Hash("exe:" + s.Target + (s.Args.Length > 0 ? "|" + s.Args : "")), Name = Trim(Regex.Replace(name, @" - Shortcut$", "")), Kind = Utility.IsMatch(name) ? Kind.Tool : Kind.App, Source = "startmenu", InstallDir = Path.GetDirectoryName(s.Target), Launch = new() { Target = Util.Norm(s.Target), Args = s.Args.Length > 0 ? s.Args : null, Cwd = Directory.Exists(s.Cwd) ? s.Cwd : null } };
            }
    }

    internal static string Trim(string s) => Regex.Replace(s, @"[™®©]", "").Replace("  ", " ").Trim();
}
