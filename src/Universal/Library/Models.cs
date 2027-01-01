namespace Universal.Library;

internal static class Kind
{
    public const string Game = "game", Rom = "rom", Port = "port", Emulator = "emulator", Launcher = "launcher", App = "app", Tool = "tool";
    public static bool Playable(string k) => k is Game or Rom or Port;
}

internal sealed class LaunchSpec
{
    /// <summary>exe | uri | aumid | rom | recomp | none | extension</summary>
    public string Type { get; set; } = "exe";
    public string Target { get; set; } = "";
    public string? Args { get; set; }
    public string? Cwd { get; set; }
}

internal sealed class RomFile
{
    public string Label { get; set; } = "";
    public string Path { get; set; } = "";
}

/// <summary>What a game is like: written by the metadata sources, or by the player when they correct something.</summary>
internal sealed class Meta
{
    public string? About { get; set; }
    public List<string>? Genres { get; set; }
    public List<string>? Tags { get; set; }
    public List<string>? Features { get; set; }
    public List<string>? Developers { get; set; }
    public List<string>? Publishers { get; set; }
    public List<string>? Series { get; set; }
    public List<string>? Regions { get; set; }
    public string? Age { get; set; }
    /// <summary>yyyy, yyyy-mm or yyyy-mm-dd</summary>
    public string? Released { get; set; }
    public int? Critic { get; set; }
    public int? Community { get; set; }
    public List<Link>? Links { get; set; }
    public List<string>? Shots { get; set; }
    public string? Cover { get; set; }
    public string? Hero { get; set; }
    /// <summary>Where the text came from, shown with it.</summary>
    public string? From { get; set; }
    public string? SteamId { get; set; }
    /// <summary>IGDB's number for the game. 0 when it was asked and doesn't have it.</summary>
    public long? Igdb { get; set; }
    /// <summary>Seconds it takes on average: straight through, with some extras, and everything there is.</summary>
    public int? Story { get; set; } public int? Extras { get; set; } public int? Full { get; set; }
    public DateTime? At { get; set; }
    /// <summary>Set once the slower lookups (critic score, encyclopedia) have been tried.</summary>
    public bool Deep { get; set; }

    static readonly System.Reflection.PropertyInfo[] Props = [.. typeof(Meta).GetProperties().Where(p => p.Name is not ("At" or "Deep"))];
    /// <summary>Fills gaps from another source, or replaces what's here when the other one is the player's.</summary>
    public Meta With(Meta? o, bool over = false)
    {
        var m = (Meta)MemberwiseClone(); if (o is null) return m;
        foreach (var p in Props) if (p.GetValue(o) is { } v && (over || p.GetValue(m) is null)) { if (p.Name == nameof(From) && !(over || About is null && o.About != null)) continue; p.SetValue(m, v); }
        if (!over && About is null && o.About != null) m.From = o.From; // the credit follows the text
        return m;
    }
}
internal sealed class Link { public string Name { get; set; } = ""; public string Url { get; set; } = ""; }

/// <summary>Another way to start a game: a mod launcher, a level editor, a web page, a script.</summary>
internal sealed class PlayAction
{
    public string Name { get; set; } = "";
    /// <summary>file | url | emulator | script</summary>
    public string Type { get; set; } = "file";
    public string Target { get; set; } = "";
    public string? Args { get; set; }
    public string? Cwd { get; set; }
}

/// <summary>Programs or scripts to run around a game.</summary>
internal sealed class Hooks
{
    public string? Before { get; set; }
    public string? Started { get; set; }
    public string? After { get; set; }
}

internal sealed class Entry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = Library.Kind.App;
    public string Source { get; set; } = "pc";
    public string? System { get; set; }
    public LaunchSpec Launch { get; set; } = new();
    public string? InstallDir { get; set; }
    public string? EmulatorId { get; set; }
    public string? SteamAppId { get; set; }
    /// <summary>Local image that shipped with the program (store logo, Steam cache), if any.</summary>
    public string? LocalArt { get; set; }
    /// <summary>False for games you own but haven't installed. Starting one asks its store to install it.</summary>
    public bool Installed { get; set; } = true;
    public string? InstallUri { get; set; }
    public string? UninstallUri { get; set; }
    public long Size { get; set; }
    /// <summary>What the store says about time played, before Universal started counting.</summary>
    public long StorePlay { get; set; }
    public DateTime? StoreLast { get; set; }
    /// <summary>When a game Steam has never started on this PC was installed.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public DateTime? Unplayed { get; set; }
    /// <summary>The console a PC version was made from, and which recomp it is.</summary>
    public string? Origin { get; set; }
    public string? Recomp { get; set; }
    public string? RecompGame { get; set; }
    /// <summary>Region or revision variants of the same ROM; the first is the default.</summary>
    public List<RomFile>? Files { get; set; }

    // Everything below belongs to the player and survives rescans.
    public string? CustomName { get; set; }
    public string? CustomKind { get; set; }
    public bool Favorite { get; set; }
    public bool Hidden { get; set; }
    public DateTime Added { get; set; }
    public DateTime? LastPlayed { get; set; }
    public long PlaySeconds { get; set; }
    /// <summary>auto | pad | mouse</summary>
    public string Input { get; set; } = "auto";
    public bool? Borderless { get; set; }
    public string? Emulator { get; set; }
    public string? ExtraArgs { get; set; }
    /// <summary>Path of the version to start, when there are several.</summary>
    public string? Version { get; set; }
    /// <summary>These follow the setting for all games until they're set for this one.</summary>
    public bool? Resume { get; set; }
    public bool? SteamInput { get; set; }
    public bool? SetUpPads { get; set; }
    /// <summary>How a Wii game is played with a controller: nunchuk, sideways, classic or gamecube. Null goes by the game.</summary>
    public string? Wii { get; set; }
    /// <summary>Emulator choices for this game only. See RetroOptions and ConsoleOptions.</summary>
    public Dictionary<string, string>? Retro { get; set; }
    /// <summary>The player says which game this is an edition of, or that it stands alone. See Editions.</summary>
    public string? Game { get; set; }
    /// <summary>The Steam id of the game the player says this is, or "none". See Matching.</summary>
    public string? Match { get; set; }
    /// <summary>The player looked at this program and it isn't a game.</summary>
    public bool NotGame { get; set; }
    /// <summary>When this edition was last chosen, so it's the one offered first.</summary>
    public DateTime? Picked { get; set; }
    public bool Manual { get; set; }
    public int PlayCount { get; set; }
    public DateTime? Modified { get; set; }
    /// <summary>Id from Settings.Statuses.</summary>
    public string? Status { get; set; }
    public int? Score { get; set; }
    public string? Notes { get; set; }
    public string? SortName { get; set; }
    public List<string>? Lists { get; set; }
    /// <summary>The player's corrections, field by field. They win over anything downloaded.</summary>
    public Meta? Edits { get; set; }
    public List<PlayAction>? Actions { get; set; }
    /// <summary>Which way to start it without asking. -1 is the normal one, null asks when there's a choice.</summary>
    public int? Way { get; set; }
    public Hooks? Hooks { get; set; }
    public bool SkipSharedHooks { get; set; }
    public bool? Hdr { get; set; }
    /// <summary>A folder or a program name, for games whose real process Universal can't work out.</summary>
    public string? Watch { get; set; }

    public string EffectiveKind => CustomKind ?? Kind;
    public void KeepUserData(Entry o)
    {
        CustomName = o.CustomName; CustomKind = o.CustomKind; Favorite = o.Favorite; Hidden = o.Hidden; Added = o.Added; LastPlayed = StoreLast is { } sl && sl > (o.LastPlayed ?? default) ? sl : o.LastPlayed;
        PlaySeconds = Math.Max(o.PlaySeconds, StorePlay); Input = o.Input; Borderless = o.Borderless; Emulator = o.Emulator; ExtraArgs = o.ExtraArgs; Manual = o.Manual; Version = o.Version; Resume = o.Resume; SteamInput = o.SteamInput; SetUpPads = o.SetUpPads; Wii = o.Wii; Retro = o.Retro;
        PlayCount = o.PlayCount; Modified = o.Modified; Status = o.Status; Score = o.Score; Notes = o.Notes; SortName = o.SortName; Lists = o.Lists; Edits = o.Edits; Actions = o.Actions; Way = o.Way; Hooks = o.Hooks; SkipSharedHooks = o.SkipSharedHooks; Hdr = o.Hdr; Watch = o.Watch; Match = o.Match; NotGame = o.NotGame; Game = o.Game; Picked = o.Picked;
        if (Size == 0) Size = o.Size; SteamAppId ??= o.SteamAppId;
    }
}

internal sealed record EmuProfile(string Name, string Exe, string Args, List<string> Systems, List<string> Exts, List<string> Files, string? Core);
internal sealed record EmuDef(string Id, string Name, string? Website, List<EmuProfile> Profiles);
internal sealed record SystemDef(string Id, string Short, string Name, string Maker, int Year, List<string> Exts, List<string> Folders, string Db, List<string> Emulators, List<string> Cores, string Color);
