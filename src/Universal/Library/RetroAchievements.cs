using System.IO;
using System.Net.Http;
using System.Text.Json;
using Universal.Core;
using Universal.Emulation;
using Universal.Store;

namespace Universal.Library;

/// <summary>
/// The player's RetroAchievements account. The password is used once, to get the token emulators sign in with, and never kept.
/// Unlocking is up to the emulators: this only signs them in, and reads what has been unlocked.
/// </summary>
internal sealed class RetroAchievements(Settings settings)
{
    /// <summary>Another address to talk to instead, for tests.</summary>
    static readonly string? Pretend = Environment.GetEnvironmentVariable("UNIVERSAL_TEST_RA") is { Length: > 0 } t && Paths.Testing ? t.TrimEnd('/') : null;
    static string Site => Pretend ?? "https://retroachievements.org";
    /// <summary>The site shows a note to programs it doesn't know, dressed up as an achievement with a number from up here.</summary>
    const long Notes = 101_000_000;

    static readonly Dictionary<string, int> Consoles = new()
    {
        ["sega_genesis"] = 1, ["nintendo_64"] = 2, ["nintendo_super_nes"] = 3, ["nintendo_gameboy"] = 4, ["nintendo_gameboyadvance"] = 5, ["nintendo_gameboycolor"] = 6, ["nintendo_nes"] = 7, ["nec_turbografx_16"] = 8, ["nec_supergrafx"] = 8, ["sega_cd"] = 9, ["sega_32x"] = 10,
        ["sega_mastersystem"] = 11, ["sony_playstation"] = 12, ["atari_lynx"] = 13, ["snk_neogeopocket"] = 14, ["snk_neogeopocket_color"] = 14, ["sega_gamegear"] = 15, ["nintendo_gamecube"] = 16, ["atari_jaguar"] = 17, ["nintendo_ds"] = 18, ["nintendo_wii"] = 19, ["sony_playstation2"] = 21,
        ["magnavox_odyssey_2"] = 23, ["pokemon_mini"] = 24, ["atari_2600"] = 25, ["arcade"] = 27, ["nintendo_virtualboy"] = 28, ["microsoft_msx"] = 29, ["microsoft_msx2"] = 29, ["sega_sg1000"] = 33, ["amstrad_cpc"] = 37, ["sega_saturn"] = 39, ["sega_dreamcast"] = 40, ["sony_psp"] = 41,
        ["3do"] = 43, ["coleco_vision"] = 44, ["mattel_intellivision"] = 45, ["vectrex"] = 46, ["nec_pc88"] = 47, ["nec_pcfx"] = 49, ["atari_7800"] = 51, ["bandai_wonderswan"] = 53, ["bandai_wonderswan_color"] = 53, ["snk_neogeo_cd"] = 56, ["fairchild_channelf"] = 57, ["watara_supervision"] = 63,
        ["megaduck"] = 69, ["arduboy"] = 71, ["wasm4"] = 72, ["nec_turbografx_cd"] = 76, ["uzebox"] = 80, ["nintendo_famicom_disk"] = 81,
    };

    // ---------- what's remembered ----------
    public sealed class Names { public DateTime At { get; set; } public Dictionary<string, string> Games { get; set; } = []; }
    public sealed class Count { public int Total { get; set; } public int Got { get; set; } }
    public sealed class Kept
    {
        /// <summary>Every game the site knows, by console.</summary>
        public Dictionary<int, Names> Names { get; set; } = [];
        public Dictionary<string, Count> Mine { get; set; } = [];
        /// <summary>Which game a ROM is, as the emulator worked it out. Better than going by the name.</summary>
        public Dictionary<string, string> Games { get; set; } = [];
        /// <summary>When something was unlocked here. The site only says that it was.</summary>
        public Dictionary<string, DateTime> At { get; set; } = []; public Dictionary<string, DateTime> When { get; set; } = [];
    }
    static string FileOf => Path.Combine(Paths.Data, "retroachievements.json");
    readonly object gate = new(); Kept? kept; readonly Dictionary<int, Dictionary<string, string>> keys = []; readonly Dictionary<string, (DateTime At, Trophies.Set Set)> sets = []; DateTime asked; readonly SemaphoreSlim one = new(1);
    Kept K => kept ??= Json.Load<Kept>(FileOf) ?? new();
    void Save() { try { Json.Save(FileOf, K); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("retroachievements: " + e.Message); } }

    public bool On => settings.RaUser is { Length: > 0 } && settings.RaToken is { Length: > 0 };
    /// <summary>The site didn't take the token any more, so the player has to sign in again.</summary>
    public bool Lapsed { get; private set; }
    public void Lapse() { if (Lapsed || !On) return; Lapsed = true; Changed?.Invoke(); }
    public event Action? Changed;

    // ---------- talking to the site ----------
    sealed class Refused(string m) : IOException(m);
    async Task<JsonElement> Ask(string what, params (string, string)[] more)
    {
        var form = new Dictionary<string, string> { ["r"] = what }; foreach (var (k, v) in more) form[k] = v;
        try
        {
            using var q = new HttpRequestMessage(HttpMethod.Post, Site + "/dorequest.php") { Content = new FormUrlEncodedContent(form) }; q.Headers.UserAgent.Clear(); q.Headers.UserAgent.ParseAdd($"Universal/{typeof(RetroAchievements).Assembly.GetName().Version!.ToString(3)}");
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(20)); using var r = await Net.Http.SendAsync(q, wait.Token); var body = await r.Content.ReadAsStringAsync(wait.Token);
            using var d = JsonDocument.Parse(body); var e = d.RootElement.Clone(); if (e.ValueKind != JsonValueKind.Object) throw new IOException("RetroAchievements sent something unexpected. Try again later.");
            if (e.TryGetProperty("Success", out var ok) && ok.ValueKind == JsonValueKind.True) return e;
            if ((int)r.StatusCode is 401 or 403) throw new Refused("RetroAchievements didn't accept that sign-in."); throw new IOException("RetroAchievements couldn't answer that. Try again later.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { Log.Warn($"retroachievements {what}: {e.Message}"); throw new IOException("RetroAchievements didn't answer. Check the connection and try again."); }
    }
    async Task<JsonElement> AskMine(string what, params (string, string)[] more)
    {
        try { return await Ask(what, [("u", settings.RaUser!), ("t", settings.RaToken!), .. more]); } catch (Refused) { Lapse(); throw; }
    }

    public async Task SignIn(string user, string password)
    {
        if (user.Length == 0 || password.Length == 0) throw new IOException("Both the user name and the password are needed.");
        JsonElement r; try { r = await Ask("login2", ("u", user), ("p", password)); } catch (Refused) { throw new IOException("RetroAchievements didn't accept that user name and password."); }
        if (r.TryGetProperty("Token", out var t) && t.GetString() is { Length: > 0 } token) (settings.RaUser, settings.RaToken) = (r.TryGetProperty("User", out var u) && u.GetString() is { Length: > 0 } n ? n : user, token); else throw new IOException("RetroAchievements sent something unexpected. Try again later.");
        settings.Save(); lock (gate) { K.Mine = []; K.At = []; K.When = []; sets.Clear(); Save(); } Lapsed = false; asked = default; Changed?.Invoke();
    }
    /// <summary>Takes the account out of everything it was put into.</summary>
    public void SignOut()
    {
        (settings.RaUser, settings.RaToken) = (null, null); settings.Save(); lock (gate) { K.Mine = []; K.At = []; K.When = []; sets.Clear(); Save(); } Lapsed = false; asked = default;
        try { if (Directory.Exists(StoreService.AppsDir)) foreach (var d in Directory.EnumerateDirectories(StoreService.AppsDir)) Forget(d); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("retroachievements sign out: " + e.Message); }
        Changed?.Invoke();
    }
    internal static void Forget(string dir)
    {
        foreach (var n in new[] { "retroarch.cfg", "marquee.cfg" }) if (Path.Combine(dir, n) is var f && File.Exists(f)) { var l = File.ReadAllLines(f); var k = l.Where(x => !x.StartsWith("cheevos_token") && !x.StartsWith("cheevos_username") && !x.StartsWith("cheevos_password") && !x.StartsWith("cheevos_enable ")).ToArray(); if (k.Length != l.Length) File.WriteAllLines(f, k); }
        var secret = Path.Combine(dir, "inis", "secrets.ini"); if (File.Exists(secret)) File.Delete(secret);
        var path = Path.Combine(dir, "inis", "PCSX2.ini"); if (File.Exists(path)) { var ini = new Ini(File.ReadAllText(path)); if (ini.Has("Achievements", "Username")) { ini.Set("Achievements", "Enabled", "false"); ini.Set("Achievements", "Username", ""); File.WriteAllText(path, ini.ToString()); } }
    }

    // ---------- the emulators ----------
    /// <summary>What RetroArch needs to know. It writes a log so Universal can show what gets unlocked, and leaves showing it to Universal.</summary>
    public static IEnumerable<(string, string)> RetroArch(Settings s, bool hardcore, string log)
    {
        if (s.RaUser is not { Length: > 0 } user || s.RaToken is not { Length: > 0 } token) return [];
        static string B(bool b) => b ? "true" : "false"; var own = B(!s.TrophyPopups);
        return [("cheevos_enable", "true"), ("cheevos_username", user), ("cheevos_token", token), ("cheevos_password", ""), ("cheevos_hardcore_mode_enable", B(hardcore)), ("cheevos_visibility_unlock", own), ("cheevos_visibility_account", "false"), ("cheevos_visibility_mastery", own), ("cheevos_unlock_sound_enable", "false"),
            ("log_verbosity", "true"), ("frontend_log_level", "1"), ("log_to_file", "true"), ("log_to_file_timestamp", "false"), ("log_dir", log.Replace('\\', '/')), .. Pretend is null ? new (string, string)[0] : [("cheevos_custom_host", Pretend)]];
    }
    public static void Pcsx2(Settings s, bool hardcore, Ini ini, string dir)
    {
        if (s.RaUser is not { Length: > 0 } user || s.RaToken is not { Length: > 0 } token) return; const string A = "Achievements"; static string B(bool b) => b ? "true" : "false";
        ini.Set(A, "Enabled", "true"); ini.Set(A, "Username", user); ini.Set(A, "ChallengeMode", B(hardcore)); ini.Set(A, "Notifications", B(!s.TrophyPopups)); ini.Set(A, "UnlockSound", "false"); ini.Set(A, "InfoSound", "false"); ini.Set("Logging", "EnableFileLogging", "true"); if (Pretend != null) ini.Set(A, "Host", Pretend);
        var f = Path.Combine(dir, "inis", "secrets.ini"); var secret = new Ini(File.Exists(f) ? File.ReadAllText(f) : ""); secret.Set(A, "Token", token); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, secret.ToString());
    }

    // ---------- which game is which ----------
    /// <summary>The emulator worked out what this ROM is.</summary>
    public void Learn(string entry, string game) { lock (gate) { if (K.Games.GetValueOrDefault(entry) == game) return; K.Games[entry] = game; Save(); } }
    public string? GameFor(Entry e)
    {
        if (e.EffectiveKind != Kind.Rom || e.System is null) return null; lock (gate) { if (K.Games.GetValueOrDefault(e.Id) is { } sure) return sure; return Consoles.TryGetValue(e.System, out var c) ? KeysOf(c)?.GetValueOrDefault(Titles.Key(e.Name)) : null; }
    }
    Dictionary<string, string>? KeysOf(int console) => keys.TryGetValue(console, out var d) ? d : K.Names.TryGetValue(console, out var n) ? keys[console] = ByName(n.Games) : null;
    /// <summary>Games by what they're called. Hacks, homebrew and extra sets carry a mark in their names and are left out.</summary>
    internal static Dictionary<string, string> ByName(Dictionary<string, string> games)
    {
        var d = new Dictionary<string, string>();
        foreach (var (id, name) in games.OrderBy(g => int.TryParse(g.Key, out var n) ? n : 0)) if (!name.StartsWith('~') && !name.Contains("[Subset")) foreach (var part in name.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) if (Titles.Key(part) is { Length: > 0 } k) d.TryAdd(k, id);
        return d;
    }
    public string? NameOf(string game) { lock (gate) return K.Names.Values.Select(n => n.Games.GetValueOrDefault(game)).FirstOrDefault(n => n != null); }

    // ---------- what has been unlocked ----------
    public Dictionary<string, Count> Mine { get { lock (gate) return new(K.Mine); } }
    /// <summary>Asks how far the player is on these consoles, at most every ten minutes. True if there was something new.</summary>
    public async Task<bool> Refresh(IEnumerable<string> systems, bool now = false)
    {
        if (!On || Lapsed || !now && asked > DateTime.Now.AddMinutes(-10) || !await one.WaitAsync(0)) return false;
        try
        {
            var before = JsonSerializer.Serialize(Mine); var fresh = new Dictionary<string, Count>();
            foreach (var c in systems.Distinct().Select(s => Consoles.GetValueOrDefault(s)).Where(c => c > 0).Distinct())
            {
                bool old; lock (gate) old = !K.Names.TryGetValue(c, out var n) || n.At < DateTime.Now.AddDays(-14);
                if (old && (await Ask("gameslist", ("c", $"{c}"))).TryGetProperty("Response", out var l) && l.ValueKind == JsonValueKind.Object) { var games = l.EnumerateObject().ToDictionary(g => g.Name, g => g.Value.GetString() ?? ""); lock (gate) { K.Names[c] = new() { At = DateTime.Now, Games = games }; keys.Remove(c); } }
                if ((await AskMine("allprogress", ("c", $"{c}"))).TryGetProperty("Response", out var p) && p.ValueKind == JsonValueKind.Object) foreach (var g in p.EnumerateObject()) { int N(string k) => g.Value.TryGetProperty(k, out var v) && v.TryGetInt32(out var i) ? i : 0; fresh[g.Name] = new() { Total = N("Achievements"), Got = Math.Max(N("Unlocked"), N("UnlockedHardcore")) }; }
            }
            asked = DateTime.Now; lock (gate) { K.Mine = fresh; Save(); } return JsonSerializer.Serialize(fresh) != before;
        }
        catch (IOException e) { Log.Warn("retroachievements: " + e.Message); asked = DateTime.Now.AddMinutes(-8); return false; }
        finally { one.Release(); }
    }
    /// <summary>When something was last unlocked in this game here, as far as that's known.</summary>
    public DateTime? Last(string game) { lock (gate) return K.When.TryGetValue(game, out var t) ? t : null; }
    static string Page(string game) => Path.Combine(Paths.Cache, "retroachievements", game + ".json");
    /// <summary>All there is to get in one game. Without a connection it's what was there last time.</summary>
    public async Task<Trophies.Set?> For(string game)
    {
        if (!On || !game.All(char.IsAsciiDigit)) return null; lock (gate) if (sets.TryGetValue(game, out var had) && had.At > DateTime.Now.AddMinutes(-10)) return had.Set;
        try
        {
            if (Lapsed) throw new IOException("signed out"); var about = AskMine("achievementsets", ("g", game)); var got = await Task.WhenAll(new[] { "0", "1" }.Select(h => AskMine("unlocks", ("g", game), ("h", h)))); Trophies.Set? s; var page = await about; lock (gate) s = Read(game, page, got, K.At);
            if (s is null) return null; Directory.CreateDirectory(Path.GetDirectoryName(Page(game))!); Json.Save(Page(game), s); lock (gate) sets[game] = (DateTime.Now, s); return s;
        }
        catch (IOException) { return Json.Load<Trophies.Set>(Page(game)); }
    }
    internal static Trophies.Set? Read(string game, JsonElement about, JsonElement[] unlocks, Dictionary<string, DateTime> at)
    {
        string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null; double N(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        var got = unlocks.Where(u => u.TryGetProperty("UserUnlocks", out var l) && l.ValueKind == JsonValueKind.Array).SelectMany(u => u.GetProperty("UserUnlocks").EnumerateArray()).Where(v => v.ValueKind == JsonValueKind.Number).Select(v => v.GetInt64()).ToHashSet(); var all = new List<Trophies.One>();
        // The first one is the game itself. Others are extras that players add to it, and don't count towards finishing it.
        if (about.TryGetProperty("Sets", out var sets) && sets.ValueKind == JsonValueKind.Array && sets.GetArrayLength() > 0 && sets.EnumerateArray().Where(s => S(s, "Type") is null or "core").Append(sets[0]).First().TryGetProperty("Achievements", out var l) && l.ValueKind == JsonValueKind.Array)
            foreach (var a in l.EnumerateArray()) if ((long)N(a, "ID") is > 0 and < Notes and var id && (int)N(a, "Flags") is 0 or 3 && S(a, "Title") is { } title) all.Add(new(title, S(a, "Description"), got.Contains(id), got.Contains(id) && at.TryGetValue($"{id}", out var when) ? when : null, N(a, "Rarity"), got.Contains(id) ? S(a, "BadgeURL") : S(a, "BadgeLockedURL") ?? S(a, "BadgeURL"), 0, 0, $"{id}", (int)N(a, "Points")));
        return all.Count == 0 ? null : Trophies.Set.Of("ra", game, all, S(about, "Title"), S(about, "ImageIconUrl"));
    }
    /// <summary>One was unlocked just now.</summary>
    public async Task<Trophies.One?> Won(string? game, string id)
    {
        var s = game is null ? null : await For(game); lock (gate) { K.At[id] = DateTime.Now; if (game != null) { K.When[game] = DateTime.Now; sets.Remove(game); if (K.Mine.TryGetValue(game, out var c)) c.Got = Math.Min(c.Total, c.Got + 1); else if (s != null) K.Mine[game] = new() { Total = s.Total, Got = 1 }; } Save(); }
        asked = default; return s?.List.FirstOrDefault(o => o.Id == id);
    }
}
