using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Summa.Core;

internal static class Json
{
    public static readonly JsonSerializerOptions Opt = new(JsonSerializerDefaults.Web)
    { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    static readonly JsonSerializerOptions Pretty = new(Opt) { WriteIndented = true };
    public static string Write(object? o) => JsonSerializer.Serialize(o, Opt);
    public static T? Read<T>(string s) => JsonSerializer.Deserialize<T>(s, Opt);
    public static T? Load<T>(string path)
    {
        foreach (var p in new[] { path, path + ".bak" })
            try { if (File.Exists(p)) return Read<T>(File.ReadAllText(p)); }
            catch (Exception e) { Log.Warn($"Could not read {p}: {e.Message}"); }
        return default;
    }
    /// <summary>Writes beside the target then swaps, keeping the previous file as .bak, so a crash can't leave half a library.</summary>
    static readonly object saving = new();
    /// <summary>One at a time: two downloads that end together both save the settings.</summary>
    public static void Save(string path, object o, bool pretty = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        lock (saving)
        {
            string text; for (var i = 0; ; i++) try { text = JsonSerializer.Serialize(o, pretty ? Pretty : Opt); break; } catch (InvalidOperationException) when (i < 5) { Thread.Sleep(20); } // a list was being added to
            File.WriteAllText(tmp, text);
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak"); else File.Move(tmp, path);
        }
    }
}

internal static class Paths
{
    public static string Data { get; private set; } = Home();
    /// <summary>
    /// Summa was called Universal up to 0.10, and Marquee before that. A PC that ran one of those keeps its folder: installed games,
    /// emulator settings and saves in there refer to each other by full path, so moving it would break them. One missing file mustn't
    /// make it look like a PC that never had Summa, so any of the files that matter counts.
    /// </summary>
    static string Home() => Home(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    /// <summary>What Summa was called before, oldest first.</summary>
    public static string[] Former => ["Marquee", "Universal"];
    internal static string Home(string root)
    {
        bool Has(string n, params string[] any) => any.Any(f => File.Exists(Path.Combine(root, n, f)));
        return Path.Combine(root, Former.FirstOrDefault(n => Has(n, "settings.json")) ?? (Has("Summa", "settings.json") ? "Summa" : Former.FirstOrDefault(n => Has(n, "settings.json.bak", "library.json")) ?? "Summa"));
    }
    public static string App => AppContext.BaseDirectory;
    public static string Exe => Path.Combine(App, "Summa.exe");
    /// <summary>Set while testing on a real PC: only ROMs and hand-added games start, and nothing outside is touched.</summary>
    public static readonly bool Testing = Environment.GetEnvironmentVariable("SUMMA_TEST_SAFE") == "1", TestBuilds = Environment.GetEnvironmentVariable("SUMMA_TEST_RECOMPS") == "1", TestStore = Environment.GetEnvironmentVariable("SUMMA_TEST_STORE") == "1";
    public static string Art => Path.Combine(Data, "art");
    public static string Cache => Path.Combine(Data, "cache");
    public static string Bundled(string name) => Path.Combine(App, "data", name);
    public static void Use(string dir) { Data = Path.GetFullPath(dir); DataArg = $"--data \"{Data.TrimEnd('\\')}\" "; }
    /// <summary>Anything that starts another copy of Summa has to pass this on, or that copy looks in the default folder.</summary>
    public static string DataArg { get; private set; } = "";
}

internal static class Log
{
    static readonly BlockingCollection<string> Q = [];
    static Log()
    {
        new Thread(() =>
        {
            foreach (var l in Q.GetConsumingEnumerable())
                try
                {
                    var f = Path.Combine(Paths.Data, "summa.log");
                    Directory.CreateDirectory(Paths.Data);
                    if (new FileInfo(f) is { Exists: true, Length: > 2_000_000 }) File.Move(f, f + ".old", true);
                    File.AppendAllText(f, l + "\n");
                }
                catch { }
        })
        { IsBackground = true, Name = "log" }.Start();
    }
    static void W(string lv, string m) => Q.Add($"{DateTime.Now:MM-dd HH:mm:ss.fff} {lv} {m}");
    public static void Info(string m) => W("INFO", m);
    public static void Warn(string m) => W("WARN", m);
    public static void Error(string m, Exception? e = null) => W("FAIL", m + (e is null ? "" : " " + e));
}

internal static class Net
{
    public static readonly HttpClient Http = Make();
    static HttpClient Make()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(10), ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = TimeSpan.FromSeconds(100) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Summa/0.1");
        return h;
    }
}

internal static class Util
{
    public static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s.ToLowerInvariant())))[..16].ToLowerInvariant();
    public static uint Crc32(ReadOnlySpan<byte> d)
    {
        return ~CrcMore(0xFFFFFFFFu, d);
    }
    /// <summary>Eight bytes at a time: a whole disc image has to go through here.</summary>
    public static uint CrcMore(uint c, ReadOnlySpan<byte> d)
    {
        var t = Crc8; var i = 0;
        for (; i + 8 <= d.Length; i += 8)
        {
            var a = c ^ (uint)(d[i] | d[i + 1] << 8 | d[i + 2] << 16 | d[i + 3] << 24);
            c = t[7, (byte)a] ^ t[6, (byte)(a >> 8)] ^ t[5, (byte)(a >> 16)] ^ t[4, a >> 24] ^ t[3, d[i + 4]] ^ t[2, d[i + 5]] ^ t[1, d[i + 6]] ^ t[0, d[i + 7]];
        }
        for (; i < d.Length; i++) c = CrcTable[(byte)(c ^ d[i])] ^ (c >> 8);
        return c;
    }
    static readonly uint[] CrcTable = [.. Enumerable.Range(0, 256).Select(n => { var c = (uint)n; for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320 : c >> 1; return c; })];
    static readonly uint[,] Crc8 = Slices();
    static uint[,] Slices() { var t = new uint[8, 256]; for (var n = 0; n < 256; n++) { var c = CrcTable[n]; t[0, n] = c; for (var k = 1; k < 8; k++) { c = CrcTable[(byte)c] ^ (c >> 8); t[k, n] = c; } } return t; }
    public static bool Under(string path, string dir) =>
        dir.Length > 0 && path.StartsWith(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && (path.Length == dir.TrimEnd('\\').Length || path[dir.TrimEnd('\\').Length] == '\\');
    public static string Norm(string p) { try { return Path.GetFullPath(p.Replace('/', '\\').Trim().Trim('"')).TrimEnd('\\'); } catch { return p; } }
}

internal sealed class CustomEmulator { public string Exe { get; set; } = ""; public string Name { get; set; } = ""; public string Args { get; set; } = "\"{ImagePath}\""; public List<string> Systems { get; set; } = []; }

internal sealed class Settings
{
    public bool ArtOnline { get; set; } = true;
    public bool Sounds { get; set; } = true;
    public bool BorderlessGames { get; set; } = true;
    public bool FullscreenApps { get; set; } = true;
    public bool ReturnHomeOnExit { get; set; } = true;
    public bool HoldMenuForHome { get; set; } = true;
    public bool SwapAB { get; set; }
    public bool SteamController { get; set; } = true;
    public bool StartInConsole { get; set; } = true;
    public double CursorSpeed { get; set; } = 1.0;
    public double CursorSize { get; set; } = 1.0;
    /// <summary>Whether a program gets the pointer, by file name. Kept from when the player last chose in the quick menu.</summary>
    public Dictionary<string, bool> Pointer { get; set; } = [];
    /// <summary>Clashes with Steam or Windows the player has dealt with or doesn't mind.</summary>
    public List<string> Settled { get; set; } = [];
    public string Accent { get; set; } = "theme";
    public string BrowserHome { get; set; } = "https://duckduckgo.com/";
    public List<string> ExtraFolders { get; set; } = [];
    public List<string> ExcludedFolders { get; set; } = [];
    /// <summary>System id to "emulatorId" or "retroarch:core".</summary>
    public Dictionary<string, string> SystemEmulator { get; set; } = [];
    public bool SteamBridge { get; set; }
    /// <summary>Save when a game closes and pick up there next time.</summary>
    public bool ResumeGames { get; set; } = true;
    /// <summary>What RetroArch does in every game. See RetroOptions.</summary>
    public Dictionary<string, string> Retro { get; set; } = [];
    /// <summary>How good emulated games look: auto | low | medium | high | ultra, or off for what each emulator does by itself. See Emulation.Presets.</summary>
    public string Graphics { get; set; } = "auto";
    /// <summary>System id to what was chosen for that console: things from Retro, and its own from ConsoleOptions.</summary>
    public Dictionary<string, Dictionary<string, string>> Consoles { get; set; } = [];
    /// <summary>Point each player in an emulator at the right controller when a game starts.</summary>
    public bool SetUpPads { get; set; } = true;
    /// <summary>Whoever starts the game is player 1, whatever the order says.</summary>
    public bool StarterFirst { get; set; }
    /// <summary>Controllers by key, player 1 first.</summary>
    public List<string> PadOrder { get; set; } = [];
    public DateTime? LastFullScan { get; set; }
    public DateTime? LastScan { get; set; }
    // ---------- library ----------
    /// <summary>Show games you own but haven't installed.</summary>
    public bool ShowUninstalled { get; set; } = true;
    /// <summary>Lists leave out what isn't installed, whatever else they're narrowed down to.</summary>
    public bool InstalledOnly { get; set; } = true;
    public bool ImportPlaytime { get; set; } = true;
    /// <summary>start | daily | never</summary>
    public string ScanWhen { get; set; } = "start";
    /// <summary>Entries removed for good: id to name.</summary>
    public Dictionary<string, string> Removed { get; set; } = [];
    /// <summary>Games of RecompLauncher's the player took out of the library.</summary>
    public List<string> RecompsLeft { get; set; } = [];
    public List<string> Statuses { get; set; } = ["Want to play", "Playing", "On hold", "Beaten", "Completed", "Gave up"];
    /// <summary>Saved filters, kept exactly as the UI wrote them.</summary>
    public List<System.Text.Json.JsonElement> Presets { get; set; } = [];
    /// <summary>Emulators the player taught Summa about.</summary>
    public List<CustomEmulator> CustomEmulators { get; set; } = [];
    // ---------- around a game ----------
    public Library.Hooks Hooks { get; set; } = new();
    public Dictionary<string, Library.Hooks> EmulatorHooks { get; set; } = [];
    public string? OnStart { get; set; }
    public string? OnExit { get; set; }
    /// <summary>Games from the Microsoft Store stand still while Summa is in front. They would react to the controller otherwise.</summary>
    public bool HoldStoreGames { get; set; } = true;
    public bool CloseLaunchers { get; set; }
    // ---------- look and sound ----------
    /// <summary>default, random, off, or one of <see cref="Shell.LaunchVideos"/> by id; and the ones random leaves out.</summary>
    public bool Logos { get; set; } = true; public bool StartShow { get; set; } = true; public string LaunchVideo { get; set; } = "default"; public List<string> LaunchVideoSkip { get; set; } = [];
    /// <summary>The player's own SteamGridDB key, for artwork nothing else has.</summary>
    [JsonConverter(typeof(Sealed))] public string? GridKey { get; set; }
    /// <summary>The player's own Twitch application, which IGDB answers to.</summary>
    public string? IgdbId { get; set; } [JsonConverter(typeof(Sealed))] public string? IgdbSecret { get; set; }
    /// <summary>Shows friends on Discord what is being played, and the player's own Discord application if they use one.</summary>
    public bool DiscordStatus { get; set; } public string? DiscordApp { get; set; }
    /// <summary>Lets Moonlight on another device play from here while Summa is open.</summary>
    public bool RemotePlay { get; set; } public string RemoteName { get; set; } = "Summa"; public bool RemoteGames { get; set; } = true;
    /// <summary>Turns this PC's own screens off while a device has a screen of its own.</summary>
    public bool RemoteAlone { get; set; } = true;
    /// <summary>Where A is in Nintendo games: "auto" as each was made, "right" like Nintendo, "bottom" like everyone else.</summary>
    public string NintendoButtons { get; set; } = "auto";
    /// <summary>Which pair of typefaces the interface uses.</summary>
    public string Font { get; set; } = "summa";
    /// <summary>Minutes without a press before the artwork show starts. 0 never does.</summary>
    public int Ambient { get; set; } = 5;
    /// <summary>Streaming sites on the Media and Apps pages, by id.</summary>
    public List<string> Sites { get; set; } = [];
    /// <summary>Apps the player put on the Media page or took off it. The rest are recognized by name.</summary>
    public Dictionary<string, bool> MediaApps { get; set; } = [];
    // ---------- achievements ----------
    /// <summary>Shows what you unlock at the bottom of the screen, with a sound.</summary>
    public bool TrophyPopups { get; set; } = true; public bool TrophySound { get; set; } = true;
    /// <summary>The RetroAchievements account emulators sign in with. The token stands in for the password, which isn't kept.</summary>
    /// <summary>Accounts that can fetch a torrent, and the one that does unless the player says otherwise.</summary>
    public List<Store.CloudDrive> Clouds { get; set; } = [];
    /// <summary>Where games from Epic, GOG and Amazon go when Summa installs them itself, and whether it keeps them up to date.</summary>
    public string? GamesFolder { get; set; } public bool DirectUpdates { get; set; } = true;
    public string? TorrentVia { get; set; } public string? TorrentFolder { get; set; } public List<Store.Transfer> Transfers { get; set; } = [];
    public List<Store.Got> Fetched { get; set; } = [];
    public bool TidyArchives { get; set; } = true;
    public string? RaUser { get; set; } [JsonConverter(typeof(Sealed))] public string? RaToken { get; set; }
    /// <summary>Its strict mode: no going back to a save, and more recognition for it.</summary>
    public bool RaHardcore { get; set; }
    // ---------- extras ----------
    /// <summary>The FTP server. What a device may do is read | add | full.</summary>
    public bool Ftp { get; set; } public int FtpPort { get; set; } = 2121; public string FtpUser { get; set; } = "summa"; [JsonConverter(typeof(Sealed))] public string? FtpPassword { get; set; } public string FtpAccess { get; set; } = "add"; public List<string> FtpFolders { get; set; } = [];
    /// <summary>auto | full | balanced | light: how much the graphics card has to do for the looks.</summary>
    public string Effects { get; set; } = "auto";
    /// <summary>The room takes on the color of the game or console being looked at.</summary>
    public bool GameColors { get; set; } = true;
    /// <summary>"game" takes its colors from the picture on screen.</summary>
    public string Theme { get; set; } = "game";
    /// <summary>rows | one | flow | list: how Home shows games.</summary>
    public string HomeLayout { get; set; } = "rows";
    /// <summary>A plain background and solid colors.</summary>
    public bool Contrast { get; set; }
    /// <summary>More room between letters and lines.</summary>
    public bool Airy { get; set; }
    /// <summary>Which design the looks were last chosen in. Settings from before 0.8 are moved over once, and only where they were never changed.</summary>
    public int Look { get; set; }
    /// <summary>Which one-time repairs of the library have been made.</summary>
    public int Healed { get; set; }
    /// <summary>Games next to each other in a grid. Fewer when the text is so big that names wouldn't fit.</summary>
    public int PerRow { get; set; } = 8;
    public double TextSize { get; set; } = 1;
    public bool ShowNames { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public bool ShowBattery { get; set; } = true;
    public bool Backgrounds { get; set; } = true;
    /// <summary>Pressing A opens the game's page instead of starting it.</summary>
    public bool OpenFirst { get; set; }
    /// <summary>auto | xbox | playstation | nintendo</summary>
    public string Prompts { get; set; } = "auto";
    public double SoundVolume { get; set; } = 1;
    public string? MusicFolder { get; set; }
    public double MusicVolume { get; set; } = 0.3;
    public string Language { get; set; } = "auto";
    /// <summary>Device name of the screen to use. Empty follows Windows' main one.</summary>
    public string? Screen { get; set; }
    // ---------- upkeep ----------
    /// <summary>daily | weekly | never</summary>
    public string Backup { get; set; } = "daily";
    public string? BackupFolder { get; set; }
    public bool CheckUpdates { get; set; } = true;
    /// <summary>Whether the first set-up was finished, how far it got, and what was picked in it. It carries on there after a restart.</summary>
    public bool WelcomeDone { get; set; } public int SetupAt { get; set; } public List<string>? SetupPicks { get; set; }
    /// <summary>A search of the whole PC was started and never got to its end. The next start takes it up again.</summary>
    public bool SearchDue { get; set; }
    /// <summary>Stores the player doesn't use. Their games stay out of the library.</summary>
    public List<string> StoresOff { get; set; } = [];
    /// <summary>Stores whose games aren't listed on the Store tab.</summary>
    public List<string> ShopsOff { get; set; } = [];

    static string FilePath => Path.Combine(Paths.Data, "settings.json");
    public static Settings Load() => (Json.Load<Settings>(FilePath) ?? new()).Refresh();
    public Settings Refresh()
    {
        if (Font == "universal") Font = "summa"; if (RemoteName == "Universal") RemoteName = "Summa";
        if (Look < 1)
        {
            if (Theme == "midnight" && Accent == "amber") (Theme, Accent) = ("game", "theme");
            if (Font == "marquee") Font = "summa";
        }
        // What used to be 80% is 100% now. Whoever had changed the size keeps the one they chose.
        else if (Look < 2 && TextSize != 1) TextSize = Math.Clamp(Math.Round(TextSize / .8 * 20) / 20, .5, 2.2);
        if (Theme.StartsWith("addon:")) (Theme, Accent) = ("game", "theme"); // add-ons could bring themes once
        Clouds.RemoveAll(c => c.Kind is null); // WebDAV storage, in 0.9.0 only
        Look = 2; return this;
    }
    public void Save() => Json.Save(FilePath, this, true);
}
