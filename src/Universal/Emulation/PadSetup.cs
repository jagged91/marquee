using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Universal.Core;
using Universal.Input;

namespace Universal.Emulation;

/// <summary>One line changed in somebody else's config file. Old is null when the line wasn't there; Section is null for a whole file.</summary>
internal sealed record PadChange(string File, string? Section, string Key, string? Old, string? New, string Exe);

/// <summary>
/// Points each player in an emulator at the right controller just before a game starts.
///
/// The emulator's own button layout is kept. Only which physical controller a player uses is changed, unless that player
/// has no gamepad layout at all. In emulators the player installed, every changed line is written down first and put back
/// when the game ends, or at the next start if Universal didn't get the chance.
///
/// Switch emulators are never touched. See docs/EMULATORS.md.
/// </summary>
internal sealed class PadSetup(string? data = null)
{
    /// <summary>
    /// Controllers are numbered differently depending on which Windows API the emulator's SDL happens to pick. These make every
    /// SDL pick the same ones, so the numbers Universal works out are the numbers the emulator uses.
    /// </summary>
    public static readonly Dictionary<string, string> Pins = new()
    {
        ["SDL_JOYSTICK_GAMEINPUT"] = "0", ["SDL_JOYSTICK_WGI"] = "0", ["SDL_JOYSTICK_RAWINPUT"] = "0", ["SDL_XINPUT_ENABLED"] = "1", ["SDL_JOYSTICK_HIDAPI_XBOX"] = "0",
        ["SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS"] = "1", ["SDL_GAMECONTROLLER_USE_BUTTON_LABELS"] = "0",
    };
    public static readonly string[] Supported = ["retroarch", "pcsx2", "duckstation", "dolphin", "cemu", "xemu", "rpcs3"];
    readonly string root = data ?? Paths.Data;
    string JournalPath => Path.Combine(root, "controller-changes.json");
    static readonly Lock gate = new();
    List<PadChange> journal = [];
    /// <summary>Read fresh each time: when Steam starts the game, the copy of Universal it starts does the setup.</summary>
    void Load() => journal = Json.Load<List<PadChange>>(JournalPath) ?? [];

    /// <summary>Sorts what the emulator will see into Universal's player order. Anything Universal doesn't know goes last.</summary>
    public static List<SeenPad> Order(IReadOnlyList<SeenPad> seen, IReadOnlyList<string> players) =>
        [.. seen.OrderBy(s => { for (var i = 0; i < players.Count; i++) if (players[i] == s.Path) return i; return int.MaxValue; }).ThenBy(s => s.Index)];

    // What the running game was started with, written to disk because Steam's copy of Universal may be the one starting it.
    static string StartPath => Path.Combine(Paths.Cache, "pads-at-start.json");
    public static void Remember(List<SeenPad> pads) => Json.Save(StartPath, pads);
    public static List<SeenPad>? AtStart() => Json.Load<List<SeenPad>>(StartPath);
    /// <summary>Would every player get the number they had before? Identical controllers only count as the same one in the same place.</summary>
    internal static bool SameSeats(List<SeenPad> was, List<SeenPad> now)
    {
        if (was.Count != now.Count) return false; var a = was.OrderBy(p => p.Index).ToList(); var b = now.OrderBy(p => p.Index).ToList();
        return a.Zip(b).All(x => x.First.Path == x.Second.Path || XSlot(x.First) is null && XSlot(x.Second) is null && x.First.Guid == x.Second.Guid && a.Count(o => o.Guid == x.First.Guid) == 1);
    }

    /// <summary>
    /// RetroArch loses track of its controllers when one comes or goes. Switching full screen off and on makes it count them again.
    /// Its key for that is F, unless the player moved it.
    /// </summary>
    public static bool CanRecount(string exe)
    {
        try { var ini = new Ini(File.ReadAllText(Path.Combine(Path.GetDirectoryName(exe)!, "retroarch.cfg"))); return (ini.Get("", "input_toggle_fullscreen")?.Trim('"') ?? "f") == "f" && (ini.Get("", "input_enable_hotkey")?.Trim('"') ?? "nul") == "nul"; }
        catch (IOException) { return true; }
    }

    public static int? XSlot(SeenPad p) => p.Path.StartsWith("XInput#") && int.TryParse(p.Path.AsSpan(7), out var n) ? n : null;

    /// <summary>Returns extra command line arguments. Failing here never stops a game from starting.</summary>
    public string Apply(string emulator, string exe, bool own, List<SeenPad> pads, string? system = null, string? layout = null, string? wii = null)
    {
        if (!Supported.Contains(emulator) || pads.Count == 0 && !(own && emulator is "retroarch" or "dolphin")) return "";
        try
        {
            var dir = Path.GetDirectoryName(exe)!;
            lock (gate)
            {
                Load();
                switch (emulator)
                {
                    case "retroarch": return RetroArch(dir, exe, own, pads, Buttons.RetroArch(system, layout));
                    case "pcsx2": Sony(PcsxIni(dir), exe, own, pads, "DualShock2"); break;
                    case "duckstation": Sony(DuckIni(dir), exe, own, pads, "AnalogController"); break;
                    case "dolphin": if (own) OwnDolphin(Path.Combine(root, "saves", "dolphin", "Config"), pads, system, layout, wii); else Dolphin(DolphinDir(dir), exe, own, pads, layout, wii); break;
                    case "cemu": Cemu(CemuRoot(dir), exe, own, pads, layout); break;
                    case "xemu": Xemu(File.Exists(Path.Combine(dir, "xemu.toml")) ? Path.Combine(dir, "xemu.toml") : Path.Combine(Roaming, "xemu", "xemu", "xemu.toml"), exe, own, pads); break;
                    case "rpcs3": Rpcs3(new[] { Path.Combine(dir, "portable"), dir }.Select(d => Path.Combine(d, "config", "input_configs", "global", "Default.yml")).FirstOrDefault(File.Exists), exe, own, pads); break;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { Log.Error($"controllers for {emulator}", e); }
        return "";
    }

    static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string Docs => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    static bool Portable(string dir) => File.Exists(Path.Combine(dir, "portable.txt")) || File.Exists(Path.Combine(dir, "portable.ini"));
    internal static string PcsxIni(string dir) => Portable(dir) ? Path.Combine(dir, "inis", "PCSX2.ini") : Path.Combine(Docs, "PCSX2", "inis", "PCSX2.ini");
    static string DuckIni(string dir)
    {
        if (Portable(dir)) return Path.Combine(dir, "settings.ini");
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuckStation", "settings.ini"); return File.Exists(local) ? local : Path.Combine(Docs, "DuckStation", "settings.ini");
    }
    internal static string DolphinDir(string dir) => Portable(dir) ? Path.Combine(dir, "User") : Directory.Exists(Path.Combine(Docs, "Dolphin Emulator")) ? Path.Combine(Docs, "Dolphin Emulator") : Path.Combine(Roaming, "Dolphin Emulator");

    internal static string CemuRoot(string dir) => Directory.Exists(Path.Combine(dir, "portable")) ? Path.Combine(dir, "portable") : File.Exists(Path.Combine(dir, "settings.xml")) ? dir : Path.Combine(Roaming, "Cemu");

    // ---------- RetroArch ----------
    /// <summary>SDL's standard layout, by position, so any controller SDL knows works without a RetroArch profile.</summary>
    static readonly (string, string)[] Retro =
    [
        ("b_btn", "0"), ("a_btn", "1"), ("y_btn", "2"), ("x_btn", "3"), ("select_btn", "4"), ("start_btn", "6"), ("l3_btn", "7"), ("r3_btn", "8"), ("l_btn", "9"), ("r_btn", "10"),
        ("up_btn", "11"), ("down_btn", "12"), ("left_btn", "13"), ("right_btn", "14"), ("l2_axis", "+4"), ("r2_axis", "+5"),
        ("l_x_plus_axis", "+0"), ("l_x_minus_axis", "-0"), ("l_y_plus_axis", "+1"), ("l_y_minus_axis", "-1"), ("r_x_plus_axis", "+2"), ("r_x_minus_axis", "-2"), ("r_y_plus_axis", "+3"), ("r_y_minus_axis", "-3"),
    ];
    internal static List<(string Key, string Value)> RetroArchLines(List<SeenPad> pads)
    {
        var l = new List<(string, string)> { ("input_joypad_driver", "sdl2"), ("input_autodetect_enable", "true") };
        var free = new Queue<int>(Enumerable.Range(0, 16).Except(pads.Select(p => p.Index)));
        for (var i = 0; i < 4; i++)
        {
            l.Add(($"input_player{i + 1}_joypad_index", (i < pads.Count ? pads[i].Index : free.Dequeue()).ToString())); // empty seats wait for whatever is plugged in next
            foreach (var (k, v) in Retro) l.Add(($"input_player{i + 1}_{k}", v));
        }
        return l;
    }
    string RetroArch(string dir, string exe, bool own, List<SeenPad> pads, (string, string)[]? face)
    {
        var main = Path.Combine(dir, "retroarch.cfg"); var lines = RetroArchLines(pads);
        if (!own)
        {
            // Button numbers mean something else in each of RetroArch's input drivers. The two common ones translate; the rest are left as they are.
            var mine = File.Exists(main) ? new Ini(File.ReadAllText(main)) : new(""); var driver = mine.Get("", "input_joypad_driver")?.Trim('"'); if (driver is not (null or "" or "xinput" or "sdl2")) return "";
            lines = Keep(lines, mine, driver != "sdl2");
        }
        if (face != null) lines = [.. lines.Select(x => face.FirstOrDefault(f => Regex.IsMatch(x.Key, $"^input_player\\d_{f.Item1}$")) is { Item2: { } to } ? (x.Key, to) : x)];
        var file = Path.Combine(own ? dir : root, "marquee-pads.cfg"); Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Join("\n", lines.Select(x => $"{x.Key} = \"{x.Value}\"")) + "\n", new UTF8Encoding(false));
        // RetroArch may save these into its main config when it closes, so note what was there.
        if (!own && File.Exists(main)) { var ini = new Ini(File.ReadAllText(main)); foreach (var (k, v) in lines) if (ini.Get("", k) != $"\"{v}\"") Note(new(main, "", k, ini.Get("", k), $"\"{v}\"", exe)); Keep(); }
        return file;
    }

    /// <summary>Carries over the player's own buttons and hotkeys, renumbered if they were made for the XInput driver.</summary>
    internal static List<(string Key, string Value)> Keep(List<(string Key, string Value)> lines, Ini mine, bool xinput)
    {
        string T(string v)
        {
            if (!xinput) return v;
            if (v.Length == 2 && v[0] is '+' or '-' && v[1] is '1' or '3') return (v[0] == '+' ? "-" : "+") + v[1]; // XInput's Y axes point the other way
            return v switch { "2" => "2", "3" => "3", "4" => "9", "5" => "10", "6" => "6", "7" => "4", "8" => "7", "9" => "8", "10" => "5", "h0up" => "11", "h0down" => "12", "h0left" => "13", "h0right" => "14", _ => v };
        }
        var next = lines.ToDictionary(x => x.Key, x => x.Value);
        foreach (var (k, raw) in mine.Lines("")) if (raw.Trim('"') is { Length: > 0 } v && v != "nul" && (k.EndsWith("_btn") || k.EndsWith("_axis")) && k.StartsWith("input_") && (!k.StartsWith("input_player") || next.ContainsKey(k))) next[k] = T(v);
        return [.. next.Select(x => (x.Key, x.Value))];
    }

    // ---------- PCSX2 and DuckStation ----------
    void Sony(string file, string exe, bool own, List<SeenPad> pads, string type)
    {
        if (!File.Exists(file)) return;
        Edit(file, exe, own, ini =>
        {
            ini.Set("InputSources", "SDL", "true"); var used = Numbers(pads); var free = Enumerable.Range(0, 16).Except(used).First();
            for (var i = 0; i < 2; i++)
            {
                var s = $"Pad{i + 1}"; var n = i < used.Count ? used[i] : free;
                if (own && i > 0 && ini.Lines("Pad1").Any(l => l.Value.Contains("SDL-"))) foreach (var (k, v) in ini.Lines("Pad1").ToList()) ini.Set(s, k, Regex.Replace(v, @"SDL-\d+", $"SDL-{n}")); // everyone plays with player 1's layout
                else if (ini.Lines(s).Any(l => l.Value.Contains("SDL-"))) ini.Map(s, (_, v) => Regex.Replace(v, @"SDL-\d+", $"SDL-{n}"));
                else if (own || i < pads.Count) foreach (var (k, v) in Backends.Pad) if (k != "Type") ini.Set(s, k, (type == "DualShock2" ? v : v.Replace("FaceSouth", "A").Replace("FaceEast", "B").Replace("FaceWest", "X").Replace("FaceNorth", "Y")).Replace("SDL-0", $"SDL-{n}"));
                if ((own || i < pads.Count) && ini.Get(s, "Type") is null or "None" or "") ini.Set(s, "Type", type);
            }
        });
    }
    /// <summary>Both use the controller's player number, and give out the lowest free one when it has none or it's taken.</summary>
    internal static List<int> Numbers(List<SeenPad> pads)
    {
        var by = new Dictionary<string, int>(); var taken = new HashSet<int>();
        foreach (var p in pads.OrderBy(p => p.Index)) { var n = p.PlayerIndex; if (n < 0 || !taken.Add(n)) { n = 0; while (!taken.Add(n)) n++; } by[p.Path] = n; }
        return [.. pads.Select(p => by[p.Path])];
    }

    // ---------- Dolphin ----------
    internal static string DolphinDevice(SeenPad p, List<SeenPad> all) => XSlot(p) is { } n ? $"XInput/{n}/Gamepad" : $"SDL/{all.Where(o => o.Name == p.Name && o.Index < p.Index).Count()}/{p.Name}";
    static readonly (string, string)[] GameCube =
    [
        ("Buttons/A", "`Button A`"), ("Buttons/B", "`Button X`"), ("Buttons/X", "`Button B`"), ("Buttons/Y", "`Button Y`"), ("Buttons/Z", "`Shoulder R`"), ("Buttons/Start", "Start"),
        ("Main Stick/Up", "`Left Y+`"), ("Main Stick/Down", "`Left Y-`"), ("Main Stick/Left", "`Left X-`"), ("Main Stick/Right", "`Left X+`"), ("C-Stick/Up", "`Right Y+`"), ("C-Stick/Down", "`Right Y-`"), ("C-Stick/Left", "`Right X-`"), ("C-Stick/Right", "`Right X+`"),
        ("Triggers/L", "`Trigger L`"), ("Triggers/R", "`Trigger R`"), ("Triggers/L-Analog", "`Trigger L`"), ("Triggers/R-Analog", "`Trigger R`"), ("D-Pad/Up", "`Pad N`"), ("D-Pad/Down", "`Pad S`"), ("D-Pad/Left", "`Pad W`"), ("D-Pad/Right", "`Pad E`"), ("Rumble/Motor", "Motor"),
    ];
    /// <summary>Dolphin calls the buttons A, B, X, Y on Xbox controllers and by compass point on others.</summary>
    static (string, string)[] Face(string? layout)
    {
        const string S = "`Button A` | `Button S`", E = "`Button B` | `Button E`", W = "`Button X` | `Button W`", N = "`Button Y` | `Button N`";
        return layout switch { "right" => [("Buttons/A", E), ("Buttons/B", S), ("Buttons/X", N), ("Buttons/Y", W)], "bottom" => [("Buttons/A", S), ("Buttons/B", W), ("Buttons/X", E), ("Buttons/Y", N)], _ => [] };
    }
    const string BS = "`Button A` | `Button S`", BE = "`Button B` | `Button E`", BW = "`Button X` | `Button W`", BN = "`Button Y` | `Button N`";
    /// <summary>
    /// A Wii Remote on an ordinary controller. With a Nunchuk the left stick walks and the right
    /// one points, sideways the pad is the remote's cross, and the Classic Controller is button for button.
    /// </summary>
    static readonly (string, string)[] Remote = [("Buttons/-", "Back"), ("Buttons/+", "Start"), ("Buttons/Home", "`Thumb R`"), ("Rumble/Motor", "Motor")];
    static readonly Dictionary<string, (string, string)[]> WiiMaps = new()
    {
        ["nunchuk"] =
        [
            ("Extension", "Nunchuk"), ("Options/Sideways Wiimote", "False"), ("Buttons/A", BS), ("Buttons/B", "`Trigger R` | " + BE), ("Buttons/1", BN), ("Buttons/2", "`Thumb L`"),
            ("D-Pad/Up", "`Pad N`"), ("D-Pad/Down", "`Pad S`"), ("D-Pad/Left", "`Pad W`"), ("D-Pad/Right", "`Pad E`"), ("IR/Up", "`Right Y+`"), ("IR/Down", "`Right Y-`"), ("IR/Left", "`Right X-`"), ("IR/Right", "`Right X+`"),
            ("Shake/X", BW), ("Shake/Y", BW), ("Shake/Z", BW), ("Nunchuk/Buttons/C", "`Shoulder L`"), ("Nunchuk/Buttons/Z", "`Trigger L`"), ("Nunchuk/Stick/Up", "`Left Y+`"), ("Nunchuk/Stick/Down", "`Left Y-`"), ("Nunchuk/Stick/Left", "`Left X-`"), ("Nunchuk/Stick/Right", "`Left X+`"),
            ("Nunchuk/Shake/X", "`Shoulder R`"), ("Nunchuk/Shake/Y", "`Shoulder R`"), ("Nunchuk/Shake/Z", "`Shoulder R`"),
        ],
        ["sideways"] =
        [
            ("Extension", "None"), ("Options/Sideways Wiimote", "True"), ("Buttons/2", BS), ("Buttons/1", BW), ("Buttons/A", BE), ("Buttons/B", BN), ("Shake/X", "`Shoulder R` | `Trigger R`"), ("Shake/Y", "`Shoulder R` | `Trigger R`"), ("Shake/Z", "`Shoulder R` | `Trigger R`"),
            ("D-Pad/Up", "`Pad N` | `Left Y+`"), ("D-Pad/Down", "`Pad S` | `Left Y-`"), ("D-Pad/Left", "`Pad W` | `Left X-`"), ("D-Pad/Right", "`Pad E` | `Left X+`"), ("Tilt/Forward", "`Right X+`"), ("Tilt/Backward", "`Right X-`"),
        ],
        ["classic"] =
        [
            ("Extension", "Classic"), ("Options/Sideways Wiimote", "False"), ("Buttons/-", ""), ("Buttons/+", ""), ("Classic/Buttons/A", BE), ("Classic/Buttons/B", BS), ("Classic/Buttons/X", BN), ("Classic/Buttons/Y", BW), ("Classic/Buttons/ZL", "`Shoulder L`"), ("Classic/Buttons/ZR", "`Shoulder R`"), ("Classic/Buttons/-", "Back"), ("Classic/Buttons/+", "Start"), ("Classic/Buttons/Home", "`Thumb R`"),
            ("Classic/Left Stick/Up", "`Left Y+`"), ("Classic/Left Stick/Down", "`Left Y-`"), ("Classic/Left Stick/Left", "`Left X-`"), ("Classic/Left Stick/Right", "`Left X+`"), ("Classic/Right Stick/Up", "`Right Y+`"), ("Classic/Right Stick/Down", "`Right Y-`"), ("Classic/Right Stick/Left", "`Right X-`"), ("Classic/Right Stick/Right", "`Right X+`"),
            ("Classic/Triggers/L", "`Trigger L`"), ("Classic/Triggers/R", "`Trigger R`"), ("Classic/Triggers/L-Analog", "`Trigger L`"), ("Classic/Triggers/R-Analog", "`Trigger R`"), ("Classic/D-Pad/Up", "`Pad N`"), ("Classic/D-Pad/Down", "`Pad S`"), ("Classic/D-Pad/Left", "`Pad W`"), ("Classic/D-Pad/Right", "`Pad E`"),
        ],
    };
    public static readonly string[] WiiWays = ["nunchuk", "sideways", "classic", "gamecube"];
    static readonly Regex TakesGameCube = new(@"smash bros|project m\b|mario kart wii|radiant dawn|budokai tenkaichi|tatsunoko|mortal kombat|smash.?up|sonic colou?rs|sonic unleashed|muramasa|arc rise|nights.*dreams|metal slug|samurai shodown|king of fighters|guilty gear|naruto|resident evil archives|bleach", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex HeldSideways = new(@"new super mario bros|donkey kong country|return to dream ?land|dream collection|epic yarn|wario land|punch-?out|excite ?truck|excitebots|mario party [89]|super paper mario|klonoa|a boy and his blob|rayman origins|mega man (9|10)|castlevania.*rebirth|contra rebirth|bit\.? ?trip", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    /// <summary>What a Wii game is played with, going by its name. Most want a Nunchuk.</summary>
    internal static string WiiWay(string name) => TakesGameCube.IsMatch(name) ? "gamecube" : HeldSideways.IsMatch(name) ? "sideways" : "nunchuk";
    /// <summary>
    /// Universal's own Dolphin gets the same layout for every player, written afresh each time. All four GameCube controllers are there from the
    /// start: Dolphin counts one as plugged in only while its controller is connected, so someone can join in the middle of a game.
    /// </summary>
    internal static void OwnDolphin(string cfg, List<SeenPad> pads, string? system, string? layout, string? wii)
    {
        Directory.CreateDirectory(cfg); var seats = pads.Take(4).Select(p => DolphinDevice(p, pads)).Concat(Free(pads).Select(n => $"XInput/{n}/Gamepad")).Take(4).ToList();
        var remote = system == "nintendo_wii" && wii != null && WiiMaps.ContainsKey(wii) ? WiiMaps[wii] : null;
        void Put(string name, Action<Ini> fill) { var f = Path.Combine(cfg, name); var ini = new Ini(name == "Dolphin.ini" && File.Exists(f) ? File.ReadAllText(f) : ""); fill(ini); File.WriteAllText(f, ini.ToString(), new UTF8Encoding(false)); }
        Put("GCPadNew.ini", ini => { for (var i = 0; i < seats.Count; i++) { var s = $"GCPad{i + 1}"; ini.Set(s, "Device", seats[i]); foreach (var (k, v) in GameCube.Concat(Face(layout ?? "bottom"))) ini.Set(s, k, v); } });
        // A Wii Remote counts as switched on whether or not anyone holds it, so there are only as many as there are players.
        Put("WiimoteNew.ini", ini => { for (var i = 0; i < 4; i++) { var s = $"Wiimote{i + 1}"; var on = remote != null && i < Math.Clamp(pads.Count, 1, seats.Count); ini.Set(s, "Source", on ? "1" : "0"); if (!on) continue; ini.Set(s, "Device", seats[i]); foreach (var (k, v) in Remote.Concat(remote!)) ini.Set(s, k, v); } });
        Put("Dolphin.ini", ini => { for (var i = 0; i < 4; i++) ini.Set("Core", $"SIDevice{i}", remote is null && i < seats.Count ? "6" : "0"); });
    }
    /// <summary>Xbox controller numbers nobody has yet. Windows hands out the lowest first.</summary>
    static IEnumerable<int> Free(List<SeenPad> pads) => Enumerable.Range(0, 4).Except(pads.Select(XSlot).OfType<int>());

    /// <summary>
    /// Did somebody only join, on a seat that was kept ready for them? Everyone else has to be where they were, and the new controller has to
    /// have the number the emulator was told to expect.
    /// </summary>
    internal static bool Joined(string emulator, List<SeenPad> was, List<SeenPad> now, int seats)
    {
        var fresh = now.Where(n => was.All(w => w.Path != n.Path)).ToList(); if (fresh.Count == 0 || fresh.Count != now.Count - was.Count || now.Count > seats) return false;
        if (emulator == "dolphin") return fresh.Select(XSlot).Order().SequenceEqual(Free(was).Take(fresh.Count).Select(n => (int?)n));
        Func<List<SeenPad>, List<int>> number = emulator == "retroarch" ? l => [.. l.Select(p => p.Index)] : Numbers; var before = number(was); var all = number([.. was.Select(w => now.First(n => n.Path == w.Path)), .. fresh]);
        return all.Take(was.Count).SequenceEqual(before) && all.Skip(was.Count).Order().SequenceEqual(Enumerable.Range(0, 16).Except(before).Take(fresh.Count));
    }

    void Dolphin(string user, string exe, bool own, List<SeenPad> pads, string? layout, string? wii)
    {
        var cfg = Path.Combine(user, "Config"); if (!Directory.Exists(cfg)) return;
        static bool Pad(string? d) => d != null && (d.StartsWith("XInput/") || d.StartsWith("SDL/"));
        Edit(Path.Combine(cfg, "GCPadNew.ini"), exe, own, ini =>
        {
            for (var i = 0; i < Math.Min(4, pads.Count); i++) { var s = $"GCPad{i + 1}"; if (!Pad(ini.Get(s, "Device")) || !ini.Has(s, "Buttons/A")) foreach (var (k, v) in GameCube) ini.Set(s, k, v); ini.Set(s, "Device", DolphinDevice(pads[i], pads)); foreach (var (k, v) in Face(layout)) ini.Set(s, k, v); }
        });
        // A layout made for a gamepad is the player's own and only moves to the right controller. A Wii Remote that's still on the keyboard and mouse gets one.
        // Real Wii Remotes are left alone. Games that take a GameCube controller get only that, or one player would count as two.
        var taken = new HashSet<int>();
        Edit(Path.Combine(cfg, "WiimoteNew.ini"), exe, own, ini => { for (var i = 0; i < Math.Min(4, pads.Count); i++) { var s = $"Wiimote{i + 1}"; if (ini.Get(s, "Source") is "2") continue; if (Pad(ini.Get(s, "Device"))) { ini.Set(s, "Device", DolphinDevice(pads[i], pads)); continue; }
            if (wii is null) continue; if (!WiiMaps.TryGetValue(wii, out var map)) { ini.Set(s, "Source", "0"); continue; }
            ini.Set(s, "Source", "1"); ini.Set(s, "Device", DolphinDevice(pads[i], pads)); foreach (var (k, v) in Remote.Concat(map)) ini.Set(s, k, v); taken.Add(i); } });
        Edit(Path.Combine(cfg, "Dolphin.ini"), exe, own, ini => { for (var i = 0; i < Math.Min(4, pads.Count); i++) if (taken.Contains(i)) ini.Set("Core", $"SIDevice{i}", "0"); else if (ini.Get("Core", $"SIDevice{i}") is null or "0") ini.Set("Core", $"SIDevice{i}", "6"); });
    }

    // ---------- Cemu ----------
    static readonly Dictionary<int, int> XToSdl = new() { [12] = 0, [13] = 1, [14] = 2, [15] = 3, [4] = 6, [5] = 4, [6] = 7, [7] = 8, [8] = 9, [9] = 10, [0] = 11, [1] = 12, [2] = 13, [3] = 14, [39] = 45, [45] = 39, [41] = 47, [47] = 41 };
    static readonly Dictionary<int, int> SdlToX = XToSdl.ToDictionary(x => x.Value, x => x.Key);
    /// <summary>Moves a Cemu profile to another controller, translating button numbers when the kind of controller changes.</summary>
    internal static string? CemuProfile(string xml, SeenPad pad, List<SeenPad> all)
    {
        var x = System.Xml.Linq.XDocument.Parse(xml); var cs = x.Root!.Elements("controller").ToList(); var c = cs.FirstOrDefault(c => c.Element("api")?.Value is "XInput" or "SDLController"); if (c is null) return null;
        var was = c.Element("api")!.Value; var slot = XSlot(pad); var now = slot != null ? "XInput" : "SDLController";
        c.SetElementValue("api", now); c.SetElementValue("uuid", slot?.ToString() ?? $"{all.Count(o => o.Guid == pad.Guid && o.Index < pad.Index)}_{pad.Guid}"); c.SetElementValue("display_name", pad.Name);
        if (was != now) foreach (var b in c.Descendants("button")) if (int.TryParse(b.Value, out var n) && (now == "XInput" ? SdlToX : XToSdl).TryGetValue(n, out var to)) b.Value = to.ToString();
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + x.Root + "\n";
    }
    static readonly (int, int)[] CemuPro = [(1, 13), (2, 12), (3, 15), (4, 14), (5, 8), (6, 9), (7, 42), (8, 43), (9, 4), (10, 5), (12, 0), (13, 1), (14, 2), (15, 3), (16, 6), (17, 7), (18, 39), (19, 45), (20, 44), (21, 38), (22, 41), (23, 47), (24, 46), (25, 40)];
    static readonly (int, int)[] CemuPad = [(1, 13), (2, 12), (3, 15), (4, 14), (5, 8), (6, 9), (7, 42), (8, 43), (9, 4), (10, 5), (11, 0), (12, 1), (13, 2), (14, 3), (15, 6), (16, 7), (17, 39), (18, 45), (19, 44), (20, 38), (21, 41), (22, 47), (23, 46), (24, 40)];
    /// <summary>A, B, X and Y are the first four entries, whichever Wii U controller is being played.</summary>
    internal static string? CemuFace(string? xml, string? layout)
    {
        if (xml is null || layout is null) return xml; var x = System.Xml.Linq.XDocument.Parse(xml);
        foreach (var c in x.Root!.Elements("controller").Where(c => c.Element("api")?.Value is "XInput" or "SDLController").Take(1))
        {
            var first = c.Element("api")!.Value == "XInput" ? 12 : 0; int[] at = layout == "bottom" ? [0, 1, 2, 3] : [1, 0, 3, 2]; // bottom, right, left, top
            foreach (var e in c.Descendants("entry")) if (int.TryParse(e.Element("mapping")?.Value, out var m) && m is >= 1 and <= 4) e.SetElementValue("button", first + at[m - 1]);
        }
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + x.Root + "\n";
    }
    static string CemuDefault(int player)
    {
        const string Range = "<deadzone>0.15</deadzone><range>1</range>";
        return $"<emulated_controller><type>{(player == 0 ? "Wii U GamePad" : "Wii U Pro Controller")}</type><controller><api>XInput</api><uuid>0</uuid><display_name></display_name><rumble>0.5</rumble><axis>{Range}</axis><rotation>{Range}</rotation><trigger>{Range}</trigger><mappings>{string.Concat((player == 0 ? CemuPad : CemuPro).Select(m => $"<entry><mapping>{m.Item1}</mapping><button>{m.Item2}</button></entry>"))}</mappings></controller></emulated_controller>";
    }
    void Cemu(string root, string exe, bool own, List<SeenPad> pads, string? layout)
    {
        var dir = Path.Combine(root, "controllerProfiles"); if (!Directory.Exists(root)) return; Directory.CreateDirectory(dir);
        if (own) for (var i = pads.Count; i < 8; i++) File.Delete(Path.Combine(dir, $"controller{i}.xml")); // or the game would see players who aren't there
        for (var i = 0; i < Math.Min(4, pads.Count); i++)
        {
            var f = Path.Combine(dir, $"controller{i}.xml"); var old = File.Exists(f) ? File.ReadAllText(f) : null;
            var now = CemuFace(CemuProfile(own ? CemuDefault(i) : old ?? CemuDefault(i), pads[i], pads), layout); if (now is null || now == old) continue;
            Whole(f, old, now, exe, own);
        }
    }

    // ---------- xemu ----------
    void Xemu(string file, string exe, bool own, List<SeenPad> pads)
    {
        if (File.Exists(file)) Edit(file, exe, own, ini => { for (var i = 0; i < Math.Min(4, pads.Count); i++) if (pads[i].Guid.Length > 0) ini.Set("input.bindings", $"port{i + 1}", $"'{pads[i].Guid}'"); });
    }

    // ---------- RPCS3 ----------
    /// <summary>Its XInput layout is copied to every player with an Xbox-style controller. Other handlers use different names, so those players stay as they are.</summary>
    internal static string? Rpcs3Players(string yml, List<SeenPad> pads)
    {
        var parts = Regex.Split(yml.Replace("\r", ""), @"(?=^Player \d+ Input:)", RegexOptions.Multiline).ToList(); int At(int n) => parts.FindIndex(p => p.StartsWith($"Player {n} Input:"));
        var layout = parts.FirstOrDefault(p => Regex.IsMatch(p, @"^  Handler: ""?XInput""?\s*$", RegexOptions.Multiline)); if (layout is null) return null;
        for (var i = 0; i < Math.Min(7, pads.Count); i++)
        {
            if (XSlot(pads[i]) is not { } slot || At(i + 1) is not (>= 0 and var at)) continue;
            var block = Regex.IsMatch(parts[at], @"^  Handler: ""?XInput""?\s*$", RegexOptions.Multiline) ? parts[at] : layout;
            parts[at] = Regex.Replace(Regex.Replace(block, @"^Player \d+ Input:", $"Player {i + 1} Input:"), @"^  Device: .*$", $"  Device: \"XInput Pad #{slot + 1}\"", RegexOptions.Multiline);
        }
        return string.Concat(parts);
    }
    void Rpcs3(string? file, string exe, bool own, List<SeenPad> pads) { if (file != null && File.ReadAllText(file) is var old && Rpcs3Players(old, pads) is { } now && now != old.Replace("\r", "")) Whole(file, old, now, exe, own); }

    // ---------- keeping track ----------
    void Whole(string file, string? old, string now, string exe, bool own) { if (!own) { Note(new(file, null, "", old, now, exe)); Keep(); } Write(file, old, now); }
    void Edit(string file, string exe, bool own, Action<Ini> change)
    {
        var text = File.Exists(file) ? File.ReadAllText(file) : ""; var ini = new Ini(text); change(ini); if (ini.Changes.Count == 0) return;
        // Write down what was there before touching the file, so a crash in between can still be undone.
        if (!own) { foreach (var c in ini.Changes) Note(new(file, c.Section, c.Key, c.Old, c.New, exe)); Keep(); }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!); Save(file, text, ini);
        Log.Info($"controllers: {ini.Changes.Count} lines in {Path.GetFileName(file)}");
    }
    static void Save(string file, string before, Ini ini) => Write(file, before, ini.ToString());
    /// <summary>Keeps the file's own line endings and byte order mark.</summary>
    static void Write(string file, string? before, string text)
    {
        var mark = false; if (File.Exists(file)) { using var f = File.OpenRead(file); mark = f.ReadByte() == 0xEF; }
        if (before?.Contains("\r\n") == true) text = text.Replace("\r", "").Replace("\n", "\r\n");
        File.WriteAllText(file, text, new UTF8Encoding(mark));
    }
    void Note(PadChange c)
    {
        // Started again before the first change was undone: what we wrote ourselves isn't the player's setting.
        var i = journal.FindIndex(j => j.File == c.File && j.Section == c.Section && j.Key == c.Key && j.New == c.Old);
        if (i >= 0) journal[i] = c with { Old = journal[i].Old }; else journal.Add(c);
    }
    void Keep() { if (journal.Count > 0) Json.Save(JournalPath, journal); else foreach (var f in new[] { JournalPath, JournalPath + ".bak" }) File.Delete(f); }

    /// <summary>Puts back what was changed for one emulator, or all of them. A line the player changed meanwhile is theirs and stays.</summary>
    public void Restore(string? exe = null)
    {
        lock (gate)
        {
            Load(); if (journal.Count == 0) return;
            foreach (var g in journal.Where(j => exe is null || j.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)).GroupBy(j => j.File).ToList())
            {
                if (exe is null && System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(g.First().Exe)).Length > 0) continue; // still in use
                try
                {
                    if (File.Exists(g.Key))
                    {
                        var text = File.ReadAllText(g.Key);
                        if (g.First().Section is null) { var c = g.First(); if (Same(text, c.New)) { if (c.Old is null) File.Delete(c.File); else Write(c.File, null, c.Old); } }
                        else { var ini = new Ini(text); foreach (var c in g) ini.Swap(c.Section!, c.Key, c.New, c.Old); if (ini.Changes.Count > 0) Save(g.Key, text, ini); }
                    }
                    journal.RemoveAll(j => j.File == g.Key && (exe is null || j.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)));
                    Log.Info($"controllers: restored {Path.GetFileName(g.Key)}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"restore {g.Key}: {e.Message}"); }
            }
            Keep();
        }
    }
    static bool Same(string a, string? b) => b != null && Regex.Replace(a, @"\s+", "") == Regex.Replace(b, @"\s+", "");
}
