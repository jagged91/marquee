using System.IO;
using System.Text.RegularExpressions;

namespace Universal.Store;

/// <summary>
/// What the store won't handle: Nintendo Switch emulators, and tools for console keys or firmware. Nintendo has had
/// these taken down from GitHub repeatedly, and its case against yuzu was about getting around copy protection.
/// Universal starts one if the player already has it, and does nothing else for it: no download, link, setup, keys or firmware.
/// </summary>
internal static class Policy
{
    static readonly Regex Names = new(@"ryujinx|ryubing|(^|[/_.\-])(yuzu|suyu|sudachi|citron|eden-emu\w*|kenji-?nx|melonx|torzu|skyline-emu|strato-emu|nxemu|lockpick(_rcm)?|prod-?keys\w*)($|[/_.\-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex About = new(@"ryujinx|\b(yuzu|suyu|sudachi|citron|eden)\b.{0,40}\bemulat|switch(\s*(1|2|/\s*switch 2))?\s+emulat|emulat\w*\s+(for|of)\s+(the\s+)?(nintendo\s+)?switch\b|\bprod\.?\s?keys\b|\btitle\.?\s?keys\b|switch\s+firmware", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static bool Blocks(string repo, string? about) => Names.IsMatch(repo) || (about != null && About.IsMatch(about));
    /// <summary>Systems whose emulators Universal starts and otherwise leaves alone.</summary>
    public static bool HandsOff(string? system) => system == "nintendo_switch";
    public static void Check(string repo, string? about) { if (Blocks(repo, about)) throw new IOException("Universal doesn't install Nintendo Switch emulators, keys or firmware."); }
}
