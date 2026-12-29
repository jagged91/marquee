using System.IO;
using System.Text.RegularExpressions;
using Universal.Library;
using Microsoft.Win32;

namespace Universal.Shell;

/// <summary>Other programs that also want the home button. Universal only reads their settings; the player decides what to change.</summary>
internal static class Conflicts
{
    /// <summary>Id is remembered once the player says it's settled. Fix is what the UI offers: open Steam's settings, switch Game Bar off, or open a Windows page.</summary>
    public sealed record Item(string Id, string Title, string Body, string Fix);

    public static List<Item> Look(bool bigPicture)
    {
        var l = new List<Item>();
        try { if (SteamConfig() is { } file) l.AddRange(Steam(File.ReadAllText(file), bigPicture)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Core.Log.Warn("steam settings: " + e.Message); }
        if (SystemControl.GameBarButton) l.Add(new("gamebar", "The Xbox button opens Game Bar", "Game Bar would open on top of Universal.", "gamebar"));
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GamingConfiguration", "StartupToGamingHome", 0) is 1) l.Add(new("xboxmode", "Windows starts in Xbox mode", "The Xbox app fills the screen when you sign in. Turn it off in Windows settings, under Gaming.", "gaming"));
        return l;
    }

    /// <summary>Steam leaves a setting out while it has never been changed, and both of these start out on.</summary>
    public static IEnumerable<Item> Steam(string config, bool bigPicture)
    {
        bool On(string key) => Regex.Match(config, $"\"{key}\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase) is not { Success: true } m || m.Groups[1].Value != "0";
        if (On("Controller_CheckGuideButton")) yield return new("steam-focus", "The home button also opens Steam", "In Steam's controller settings, turn off \"Guide button focuses Steam\".", "steam");
        if (On("SteamController_Enable_Chord")) yield return new("steam-chord", "Steam has its own home button shortcuts", "In Steam's controller settings, turn off \"Enable guide button chords for controller\".", "steam");
        if (bigPicture) yield return new("steam-bigpicture", "Steam is open in Big Picture", "It can cover Universal. Leave Big Picture, and in Steam's interface settings turn off \"Start Steam in Big Picture Mode\".", "steam-interface");
    }

    /// <summary>The settings of whoever used Steam last.</summary>
    static string? SteamConfig()
    {
        if (Stores.SteamDir is not { } d || !Directory.Exists(Path.Combine(d, "userdata"))) return null;
        return Directory.GetDirectories(Path.Combine(d, "userdata")).Where(u => Path.GetFileName(u) is not ("0" or "anonymous" or "ac")).Select(u => Path.Combine(u, "config", "localconfig.vdf")).Where(File.Exists).MaxBy(File.GetLastWriteTimeUtc);
    }
}
