using System.IO;
using System.Runtime.CompilerServices;
using Universal.Core;

namespace Universal.Tests;

/// <summary>Runs before any test. Whatever saves by itself lands in a folder of its own, never in the settings of whoever runs the tests.</summary>
static class Sandbox
{
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "universal-tests-" + Environment.ProcessId);
    [ModuleInitializer]
    internal static void Begin() { Directory.CreateDirectory(Folder); Paths.Use(Folder); AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }; }
}
public class SandboxTests
{
    [Xunit.Theory, Xunit.InlineData(null, "Universal"), Xunit.InlineData("settings.json", "Marquee"), Xunit.InlineData("settings.json.bak", "Marquee"), Xunit.InlineData("library.json", "Marquee")]
    public void The_old_folder_stays_in_use_when_a_file_goes_missing(string? file, string folder)
    {
        var root = Directory.CreateTempSubdirectory("universal-home").FullName; Directory.CreateDirectory(Path.Combine(root, "Marquee")); if (file != null) File.WriteAllText(Path.Combine(root, "Marquee", file), "{}");
        Xunit.Assert.Equal(Path.Combine(root, folder), Paths.Home(root)); Directory.Delete(root, true);
    }
    [Xunit.Theory, Xunit.InlineData("settings.json.bak", "Universal"), Xunit.InlineData("settings.json", "Marquee")]
    public void A_new_folder_in_use_wins_over_leftovers(string old, string folder)
    {
        var root = Directory.CreateTempSubdirectory("universal-home").FullName; foreach (var (d, f) in new[] { ("Marquee", old), ("Universal", "settings.json") }) { Directory.CreateDirectory(Path.Combine(root, d)); File.WriteAllText(Path.Combine(root, d, f), "{}"); }
        Xunit.Assert.Equal(Path.Combine(root, folder), Paths.Home(root)); Directory.Delete(root, true);
    }
    [Xunit.Fact] public void Tests_never_use_the_real_folder() => Xunit.Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\", Paths.Data.Replace(Path.GetTempPath(), "")); }

