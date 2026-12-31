using Universal.Emulation;
using Xunit;

namespace Universal.Tests;

public class PresetTests
{
    static Card Of(string name, double gb, uint vendor = 0x10DE, uint device = 1) => new(name, vendor, device, (ulong)(gb * (1 << 30)));

    [Theory]
    [InlineData("NVIDIA GeForce RTX 5080", 15.9, 0x10DEu, "ultra")]
    [InlineData("NVIDIA GeForce RTX 3060", 12, 0x10DEu, "ultra")]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", 11, 0x10DEu, "ultra")]
    [InlineData("AMD Radeon RX 6700 XT", 12, 0x1002u, "ultra")]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", 16, 0x8086u, "ultra")]
    [InlineData("NVIDIA GeForce RTX 3050", 8, 0x10DEu, "high")]
    [InlineData("NVIDIA GeForce GTX 1070", 8, 0x10DEu, "high")]
    [InlineData("NVIDIA GeForce GTX 1650", 3.9, 0x10DEu, "high")]
    [InlineData("AMD Radeon RX 580 Series", 8, 0x1002u, "high")]
    [InlineData("NVIDIA GeForce GTX 1050", 2, 0x10DEu, "medium")]
    [InlineData("AMD Radeon 780M Graphics", 4, 0x1002u, "medium")]
    [InlineData("AMD Radeon(TM) Graphics", 0.5, 0x1002u, "medium")]
    [InlineData("Intel(R) Iris(R) Xe Graphics", 0.1, 0x8086u, "medium")]
    [InlineData("Intel(R) Arc(TM) 140V GPU (16GB)", 0.1, 0x8086u, "medium")]
    [InlineData("AMD Radeon(TM) 8060S Graphics", 8, 0x1002u, "high")]
    [InlineData("Intel(R) UHD Graphics 630", 0.1, 0x8086u, "low")]
    [InlineData("NVIDIA GeForce GT 710", 1, 0x10DEu, "low")]
    public void Cards_get_a_level_they_keep_up_with(string name, double gb, uint vendor, string level) => Assert.Equal(level, Presets.Rate(Of(name, gb, vendor)));

    [Fact]
    public void The_small_graphics_in_a_desktop_Ryzen_and_a_slow_processor_hold_a_PC_back()
    {
        Assert.Equal("low", Presets.Rate(Of("AMD Radeon(TM) Graphics", 2, 0x1002, 0x13C0)));
        var fast = Of("NVIDIA GeForce RTX 4070", 12); Assert.Equal("ultra", Presets.Suggest(fast, 16)); Assert.Equal("high", Presets.Suggest(fast, 4)); Assert.Equal("low", Presets.Suggest(fast, 2)); Assert.Equal("low", Presets.Suggest(null, 16));
    }

    [Theory]
    [InlineData("pcsx2", "ultra", 2160, "6")] [InlineData("pcsx2", "ultra", 1440, "4")] [InlineData("pcsx2", "ultra", 1080, "3")] [InlineData("pcsx2", "high", 2160, "4")] [InlineData("pcsx2", "medium", 2160, "3")] [InlineData("pcsx2", "low", 2160, "1")]
    [InlineData("mupen64plus_next", "medium", 1080, "4")] [InlineData("mupen64plus_next", "ultra", 2160, "8")] [InlineData("ppsspp", "medium", 1080, "4")] [InlineData("ppsspp", "ultra", 2160, "8")]
    [InlineData("dolphin", "ultra", 800, "2")] [InlineData("flycast", "ultra", 2160, "4")] [InlineData("melondsds", "ultra", 2160, "6")]
    public void Resolution_follows_the_screen(string runs, string level, int screen, string times) => Assert.Equal(times, Presets.For(runs, null, level, screen)["detail"]);

    [Fact]
    public void Every_preset_only_uses_choices_that_exist()
    {
        foreach (var runs in ConsoleOptions.All.Keys) foreach (var system in new[] { null, "sega_genesis", "sega_gamegear", "sega_dreamcast" }) foreach (var level in Presets.Levels) foreach (var screen in new[] { 480, 720, 800, 1080, 1440, 1600, 2160, 4320 })
            foreach (var (id, v) in Presets.For(runs, system, level, screen)) Assert.Contains(ConsoleOptions.For(runs, system), t => t.Id == id && t.Choices.Any(c => c.Id == v));
        Assert.Empty(Presets.For("dolphin", null, "off", 1080)); Assert.Empty(Presets.For("unknown", null, "ultra", 1080)); Assert.Empty(Presets.For("mgba", null, "ultra", 1080));
    }

    [Fact]
    public void A_choice_wins_over_the_preset_and_a_game_can_have_its_own_level()
    {
        var preset = Presets.For("pcsx2", null, "ultra", 2160); var c = ConsoleOptions.Chosen("pcsx2", null, new() { ["detail"] = "2" }, new() { ["far"] = "off" }, preset).ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal("2", c["EmuCore/GS|upscale_multiplier"]); Assert.Equal("0", c["EmuCore/GS|MaxAnisotropy"]); Assert.DoesNotContain("EmuCore/GS|AspectRatio", c.Keys);
        Assert.Equal("low", Presets.Level("ultra", new() { ["preset"] = "high" }, new() { ["preset"] = "low" })); Assert.Equal("high", Presets.Level("ultra", new() { ["preset"] = "high" })); Assert.Equal("off", Presets.Level("off")); Assert.Contains(Presets.Level("nonsense"), Presets.Levels);
        Assert.True(ConsoleOptions.Valid("preset", "ultra")); Assert.False(ConsoleOptions.Valid("preset", "4"));
    }
}
