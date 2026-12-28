namespace Marquee.Library;

internal static class Kind
{
    public const string Game = "game", Rom = "rom", Port = "port", Emulator = "emulator", Launcher = "launcher", App = "app", Tool = "tool";
    public static bool Playable(string k) => k is Game or Rom or Port;
}

internal sealed class LaunchSpec
{
    /// <summary>exe | uri | aumid | rom | builtin</summary>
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
    public bool Manual { get; set; }

    public string EffectiveKind => CustomKind ?? Kind;
    public void KeepUserData(Entry o)
    {
        CustomName = o.CustomName; CustomKind = o.CustomKind; Favorite = o.Favorite; Hidden = o.Hidden; Added = o.Added; LastPlayed = o.LastPlayed;
        PlaySeconds = o.PlaySeconds; Input = o.Input; Borderless = o.Borderless; Emulator = o.Emulator; ExtraArgs = o.ExtraArgs; Manual = o.Manual; Version = o.Version; Resume = o.Resume; SteamInput = o.SteamInput; SetUpPads = o.SetUpPads;
    }
}

internal sealed record EmuProfile(string Name, string Exe, string Args, List<string> Systems, List<string> Exts, List<string> Files, string? Core);
internal sealed record EmuDef(string Id, string Name, string? Website, List<EmuProfile> Profiles);
internal sealed record SystemDef(string Id, string Short, string Name, string Maker, int Year, List<string> Exts, List<string> Folders, string Db, List<string> Emulators, List<string> Cores, string Color);
