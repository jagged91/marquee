using System.IO;
using System.Runtime.CompilerServices;
using Summa.Core;

namespace Summa.Tests;

/// <summary>Runs before any test. Whatever saves by itself lands in a folder of its own, never in the settings of whoever runs the tests.</summary>
static class Sandbox
{
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "summa-tests-" + Environment.ProcessId);
    [ModuleInitializer]
    internal static void Begin() { Directory.CreateDirectory(Folder); Paths.Use(Folder); AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }; }
}
public class SandboxTests
{
    [Xunit.Theory, Xunit.InlineData(null, "Summa"), Xunit.InlineData("settings.json", "Marquee"), Xunit.InlineData("settings.json.bak", "Marquee"), Xunit.InlineData("library.json", "Marquee")]
    public void The_old_folder_stays_in_use_when_a_file_goes_missing(string? file, string folder)
    {
        var root = Directory.CreateTempSubdirectory("summa-home").FullName; Directory.CreateDirectory(Path.Combine(root, "Marquee")); if (file != null) File.WriteAllText(Path.Combine(root, "Marquee", file), "{}");
        Xunit.Assert.Equal(Path.Combine(root, folder), Paths.Home(root)); Directory.Delete(root, true);
    }
    [Xunit.Theory, Xunit.InlineData("settings.json"), Xunit.InlineData("settings.json.bak"), Xunit.InlineData("library.json")]
    public void A_folder_from_the_Universal_days_stays_in_use(string file)
    {
        var root = Directory.CreateTempSubdirectory("summa-home").FullName; Directory.CreateDirectory(Path.Combine(root, "Universal")); File.WriteAllText(Path.Combine(root, "Universal", file), "{}");
        Xunit.Assert.Equal(Path.Combine(root, "Universal"), Paths.Home(root)); Directory.Delete(root, true);
    }
    [Xunit.Theory, Xunit.InlineData("settings.json.bak", "Summa"), Xunit.InlineData("settings.json", "Marquee")]
    public void A_new_folder_in_use_wins_over_leftovers(string old, string folder)
    {
        var root = Directory.CreateTempSubdirectory("summa-home").FullName; foreach (var (d, f) in new[] { ("Marquee", old), ("Summa", "settings.json") }) { Directory.CreateDirectory(Path.Combine(root, d)); File.WriteAllText(Path.Combine(root, d, f), "{}"); }
        Xunit.Assert.Equal(Path.Combine(root, folder), Paths.Home(root)); Directory.Delete(root, true);
    }
    [Xunit.Fact] public void Tests_never_use_the_real_folder() => Xunit.Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\", Paths.Data.Replace(Path.GetTempPath(), "")); }
