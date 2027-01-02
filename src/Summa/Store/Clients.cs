using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Summa.Core;
using Summa.Library;
using Microsoft.Win32;

namespace Summa.Store;

/// <summary>A store's own app: where its maker offers it, who has to have signed it, and how its setup runs without questions.</summary>
/// <param name="Quiet">Options for a setup that asks nothing. Without them its window opens and the player goes through it.</param>
/// <param name="Admin">Windows asks for permission, which takes a mouse or keyboard.</param>
internal sealed record Client(string Id, string Name, string? Url, string Signer, string? Quiet, bool Admin);

/// <summary>
/// Gets a store's own app onto this PC and keeps the library in step with it. Setups come from the store's own address and only run
/// when Windows confirms who signed them. Signing in happens in the store's app: Summa never sees a password.
/// </summary>
internal sealed class Clients(LibraryService lib) : IDisposable
{
    public static readonly Client[] All =
    [
        new("steam", "Steam", "https://cdn.akamai.steamstatic.com/client/installer/SteamSetup.exe", "Valve", "/S", true),
        new("gog", "GOG GALAXY", "https://remote-config.gog.com/components/webinstaller?component_version=2.0.0", "GOG", "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-", true),
        new("epic", "Epic Games Launcher", "https://launcher-public-service-prod06.ol.epicgames.com/launcher/api/installer/download/EpicGamesLauncherInstaller.msi", "Epic Games", "/passive /norestart", true),
        new("xbox", "Xbox", null, "", null, false),
        new("ea", "EA app", "https://origin-a.akamaihd.net/EA-Desktop-Client-Download/installer-releases/EAappInstaller.exe", "Electronic Arts", "/passive /norestart", true),
        new("ubisoft", "Ubisoft Connect", "https://static3.cdn.ubi.com/orbit/launcher_installer/UbisoftConnectInstaller.exe", "Ubisoft", "/S", true),
        new("battlenet", "Battle.net", "https://downloader.battle.net/download/getInstaller?os=win&installer=Battle.net-Setup.exe", "Blizzard Entertainment", null, true),
        new("amazon", "Amazon Games", "https://download.amazongames.com/AmazonGamesSetup.exe", "Amazon", null, false),
        new("itch", "itch", "https://itch.io/app/download?platform=windows", "itch corp", "--silent", false),
        new("rockstar", "Rockstar Games Launcher", "https://gamedownloads.rockstargames.com/public/installer/Rockstar-Games-Launcher.exe", "Rockstar Games", null, true),
        new("legacy", "Legacy Games", "https://legacygames.com/gameslauncher/", "Legacy Interactive", null, true),
        // These only show up once they're here: Riot's setup comes with one of its games, and Humble doesn't offer its app at a fixed address.
        new("riot", "Riot Games", null, "", null, false), new("humble", "Humble App", null, "", null, false),
    ];
    public static Client Find(string id) => All.FirstOrDefault(c => c.Id == id) ?? throw new IOException("Summa doesn't know that store.");

    // ---------- is it here ----------
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string? Reg(string key, string val) { using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32); using var k = b.OpenSubKey(key); return k?.GetValue(val)?.ToString(); }
    /// <summary>The program a kind of link opens. A link can outlive the app it belonged to, so the file has to be there too.</summary>
    static string? Handler(string scheme) { using var k = Registry.ClassesRoot.OpenSubKey(scheme + @"\shell\open\command"); return ProgramOf(k?.GetValue(null)?.ToString()); }
    internal static string? ProgramOf(string? command) => command is null ? null : Regex.Match(command, "^\\s*(?:\"([^\"]+)\"|(.+?\\.exe)(?=\\s|$))", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value : null;
    /// <summary>The store app's program, if it's on this PC.</summary>
    public static string? Exe(string id)
    {
        if (Paths.Testing && Environment.GetEnvironmentVariable("SUMMA_TEST_WITHOUT")?.Split(',').Contains(id) == true) return null;
        var f = id switch
        {
            "steam" => Stores.SteamDir is { } d ? Path.Combine(d, "steam.exe") : null, "gog" => Handler("goggalaxy"), "epic" => Handler("com.epicgames.launcher"), "ea" => Handler("origin2"),
            "ubisoft" => Reg(@"SOFTWARE\Ubisoft\Launcher", "InstallDir") is { } u ? Path.Combine(u, "UbisoftConnect.exe") : null,
            "battlenet" => Reg(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Battle.net", "InstallLocation") is { } b ? Path.Combine(b, "Battle.net Launcher.exe") : null,
            "amazon" => Path.Combine(Local, @"Amazon Games\App\Amazon Games.exe"), "itch" => Handler("itch"),
            "rockstar" => Reg(@"SOFTWARE\Rockstar Games\Launcher", "InstallFolder") is { } r ? Path.Combine(r, "Launcher.exe") : null, "riot" => Stores.RiotClient(), "humble" => Handler("humble"), "legacy" => Stores.Installed("Legacy Games Launcher", "Legacy Games Launcher.exe"), _ => null,
        };
        return File.Exists(f) ? f : null;
    }
    const string XboxFamily = "Microsoft.GamingApp_8wekyb3d8bbwe";
    public static bool Here(string id) => id == "xbox" ? new global::Windows.Management.Deployment.PackageManager().FindPackagesForUser("", XboxFamily).Any() : Exe(id) != null;

    readonly ConcurrentDictionary<string, Job> jobs = new(); readonly ConcurrentDictionary<string, CancellationTokenSource> cancels = new();
    public event Action<Job>? Changed;
    /// <summary>A store app has just arrived, and what the library got out of one: the store and the games that are new.</summary>
    public event Action<Client>? Arrived; public event Action<Client, List<Entry>>? Found;
    /// <summary>Whether Summa can install from a store by itself, and whether the player signed in for that.</summary>
    public Func<string, object?> Direct = _ => null;
    static string JobId(string id) => "client:" + id;
    int Count(string id, bool? here = null) => lib.All.Count(e => e.Source == id && Kind.Playable(e.EffectiveKind) && (here is null || e.Installed == here));
    public object List() => All.Where(c => c.Url != null || c.Id == "xbox" || Here(c.Id)).Select(c => new { c.Id, c.Name, c.Admin, quiet = c.Quiet != null, here = Here(c.Id), off = lib.Off(c.Id), games = Count(c.Id), installed = Count(c.Id, true), waiting = waiting == c.Id, direct = Direct(c.Id), job = jobs.GetValueOrDefault(c.Id) });

    // ---------- installing ----------
    public void Install(string id)
    {
        var c = Find(id); if (Here(id)) { Open(id); return; }
        if (c.Url is null) { Start("ms-windows-store://pdp/?ProductId=9MV0B5HZVK9Z"); waiting = id; Watch(); return; }
        if (jobs.TryGetValue(id, out var was) && was.Error is null && was.Stage != "done") return;
        var job = jobs[id] = new Job { Repo = JobId(id), Name = c.Name, Stage = "finding" }; var stop = cancels[id] = new(); Changed?.Invoke(job);
        _ = Task.Run(async () =>
        {
            var dir = Path.Combine(Paths.Cache, "stores", id);
            void Stage(string s) { job.Stage = s; Changed?.Invoke(job); }
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
                var url = id switch { "gog" => GogSetup(await Net.Http.GetStringAsync(c.Url, stop.Token)), "legacy" => LegacySetup(await Net.Http.GetStringAsync(c.Url, stop.Token)), _ => c.Url }; var f = Path.Combine(dir, "setup" + (url.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? ".msi" : ".exe"));
                Stage("downloading"); await StoreService.Download(new(c.Name + " setup", url, 0, null), f, job, Changed, stop.Token);
                Stage("verifying"); if (Signature.Of(f) is not { } by || !by.StartsWith(c.Signer, StringComparison.OrdinalIgnoreCase)) throw new IOException($"The setup isn't signed by {c.Signer}, so it was thrown away.");
                if (Paths.Testing) throw new IOException("Setup programs are blocked while testing.");
                Stage(c.Quiet is null ? "setup" : "installing"); await Run(f, c.Quiet, stop.Token);
                // Some setups hand over to a second program and end early, so the app gets a while to turn up.
                for (var i = 0; i < 600 && !Here(id); i++) await Task.Delay(1000, stop.Token);
                if (!Here(id)) throw new IOException($"{c.Name} didn't turn up. Its setup may have been closed before it finished.");
                Log.Info($"store app installed: {id}"); waiting = id; Stage("done"); Watch(); Arrived?.Invoke(c);
            }
            catch (OperationCanceledException) { job.Error = "Cancelled"; Changed?.Invoke(job); }
            catch (Exception e) { Log.Error("store app " + id, e); job.Error = e is HttpRequestException ? "The download didn't work. Check the internet connection and try again." : e.Message; Changed?.Invoke(job); }
            finally { try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        });
    }
    public void Cancel(string id) { if (cancels.TryGetValue(id, out var c)) c.Cancel(); }
    /// <summary>GOG names its current setup in a small file instead of keeping one fixed address.</summary>
    internal static string GogSetup(string json)
    {
        using var d = JsonDocument.Parse(json); var u = d.RootElement.GetProperty("content").GetProperty("windows").GetProperty("downloadLink").GetString();
        return Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme == "https" && x.Host.EndsWith(".gog.com", StringComparison.Ordinal) ? u! : throw new IOException("GOG's setup has moved. Get it from gog.com/galaxy.");
    }
    /// <summary>Legacy Games links to its current setup from its page. Who signed it is checked like any other.</summary>
    internal static string LegacySetup(string html) => Regex.Match(html, @"https://legacy-games-desktop-launcher\.[a-z0-9]+\.cdn\.digitaloceanspaces\.com/legacy-games-launcher-setup-[\w.]+-x64-full\.exe") is { Success: true } m ? m.Value : throw new IOException("The setup has moved. Get it from legacygames.com.");
    static async Task Run(string file, string? quiet, CancellationToken ct)
    {
        var s = file.EndsWith(".msi") ? new ProcessStartInfo("msiexec", $"/i \"{file}\" {quiet}") : new ProcessStartInfo(file, quiet ?? ""); s.UseShellExecute = true;
        try
        {
            using var p = Process.Start(s) ?? throw new IOException("The setup program didn't start."); await p.WaitForExitAsync(ct);
            if (p.ExitCode is not (0 or 3010 or 1641) && quiet != null) throw new IOException($"Setup stopped before it finished (code {p.ExitCode}).");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw new IOException("Setup needs permission from Windows, and the request was declined."); }
    }

    public void Downloads() => Start("steam://open/downloads");
    /// <summary>Opens the store's app, for signing in or just to look around.</summary>
    public void Open(string id)
    {
        if (!Here(id)) throw new IOException($"{Find(id).Name} isn't on this PC."); waiting = id; Watch();
        // Links bring back a window that was put away in the tray. Starting the program again doesn't always.
        Start(id switch { "steam" => "steam://open/games", "gog" => "goggalaxy://openStoreUrl/embed.gog.com/", "epic" => "com.epicgames.launcher://library", "xbox" => $@"shell:AppsFolder\{XboxFamily}!Microsoft.Xbox.App", _ => Exe(id)! });
    }
    static void Start(string what)
    {
        if (Paths.Testing) { Log.Info("test: " + what); return; }
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true, WorkingDirectory = File.Exists(what) ? Path.GetDirectoryName(what) : null })?.Dispose(); } catch (Win32Exception e) { throw new IOException("Windows couldn't open it.", e); }
    }

    // ---------- keeping the library in step ----------
    /// <summary>Which store the player is setting up. The first games from it are worth telling about.</summary>
    volatile string? waiting; readonly List<FileSystemWatcher> eyes = []; readonly HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase); Timer? soon, look; int busy;
    /// <summary>A game is running. Its store writes files too, and the game needs the PC more than the library does.</summary>
    public Func<bool> Playing = () => false;
    /// <summary>The files each store writes when a game arrives, leaves or is bought.</summary>
    static IEnumerable<(string Dir, string Filter)> Places()
    {
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData); var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var l in Stores.SteamLibraries()) yield return (Path.Combine(l, "steamapps"), "*.acf");
        if (Stores.SteamDir is { } s && Directory.Exists(Path.Combine(s, "userdata"))) foreach (var u in Directory.GetDirectories(Path.Combine(s, "userdata"))) yield return (Path.Combine(u, @"config\librarycache"), "*.json");
        yield return (Path.Combine(common, @"Epic\EpicGamesLauncher\Data\Manifests"), "*.item"); yield return (Path.Combine(common, @"Epic\EpicGamesLauncher\Data\Catalog"), "catcache.bin");
        yield return (Path.Combine(common, @"GOG.com\Galaxy\storage"), "galaxy-2.0.db*");
        if (Exe("ubisoft") is { } ub) yield return (Path.Combine(Path.GetDirectoryName(ub)!, @"cache\configuration"), "configurations");
        yield return (Path.Combine(Local, @"Amazon Games\Data\Games\Sql"), "*.sqlite"); yield return (Path.Combine(roaming, @"itch\db"), "butler.db*"); yield return (Path.Combine(roaming, "Humble App"), "config.json"); yield return (Path.Combine(roaming, "legacy-games-launcher"), "app-state.json");
        if (Directory.Exists(Path.Combine(common, @"Riot Games\Metadata"))) foreach (var d in Directory.GetDirectories(Path.Combine(common, @"Riot Games\Metadata"))) yield return (d, "*.yaml");
    }
    /// <summary>Looks in on the stores whenever their files change. Called again when a store arrives, since its folders are new.</summary>
    public void Watch()
    {
        lock (eyes)
            foreach (var (dir, filter) in Places())
                try
                {
                    if (!Directory.Exists(dir) || !seen.Add(dir + "|" + filter)) continue;
                    var w = new FileSystemWatcher(dir, filter) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size }; w.Created += (_, _) => Soon(); w.Deleted += (_, _) => Soon(); w.Renamed += (_, _) => Soon(); w.Changed += (_, _) => Soon(); w.EnableRaisingEvents = true; eyes.Add(w);
                }
                catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { Log.Warn($"can't watch {dir}: {e.Message}"); }
        // Folders appear only after the first sign-in, and some stores write to the registry instead of a file.
        look ??= new(_ => { if (waiting != null) { Watch(); Soon(); } }, null, 20_000, 20_000);
    }
    long last;
    /// <summary>Waits for a quiet moment, but not forever: a download touches these files all the time.</summary>
    void Soon() { var now = Environment.TickCount64; var due = Math.Max(4000, last + (waiting != null ? 8000 : 45_000) - now); soon ??= new(_ => Look()); if (Interlocked.CompareExchange(ref busy, 1, 0) == 0) soon.Change(due, Timeout.Infinite); }
    void Look(bool asked = false)
    {
        last = Environment.TickCount64;
        if (!asked && Playing()) { soon?.Change(60_000, Timeout.Infinite); return; }
        try
        {
            var before = lib.All.Select(e => e.Id).ToHashSet(); if (!lib.Refresh()) return; var fresh = lib.All.Where(e => Kind.Playable(e.EffectiveKind) && !before.Contains(e.Id)).ToLookup(e => e.Source);
            foreach (var c in All) if (fresh[c.Id].ToList() is { Count: > 0 } l) { Log.Info($"{c.Id}: {l.Count} new, {Count(c.Id)} games"); Found?.Invoke(c, l); if (waiting == c.Id) waiting = null; }
        }
        catch (Exception e) { Log.Error("stores", e); }
        finally { last = Environment.TickCount64; Volatile.Write(ref busy, 0); }
    }
    /// <summary>The player asked for it.</summary>
    public Task Now() => Task.Run(() => Look(true));
    public void Dispose() { soon?.Dispose(); look?.Dispose(); lock (eyes) { foreach (var w in eyes) w.Dispose(); eyes.Clear(); } }
}
