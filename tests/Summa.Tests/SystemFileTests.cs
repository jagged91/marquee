using Summa.Emulation;
using Summa.Library;
using Summa.Recomps;
using Xunit;

namespace Summa.Tests;

public class SystemFileTests
{
    [Theory, InlineData("scph5501.bin", 524288, false, true), InlineData("ps2-0230a-20080220.bin", 4194304, false, true), InlineData("gba_bios.bin", 16384, false, true), InlineData("PS3UPDAT.PUP", 200 << 20, false, true)]
    [InlineData("notes.bin", 524288, false, false), InlineData("notes.bin", 524288, true, true), InlineData("scph5501.bin", 100, false, false), InlineData("scph5501.txt", 524288, true, false), InlineData("prod.keys", 4096, true, false)]
    public void Files_that_consoles_start_with_are_told_by_name_size_and_folder(string name, long size, bool home, bool yes) => Assert.Equal(yes, DiskScanner.LooksLikeSystemFile(name, size, home));

    [Theory, InlineData(@"D:\Emulation\Firmware.23.5.0", true), InlineData(@"D:\Emulation\ProdKeys.NET-v23.5.0", true), InlineData(@"D:\yuzu\keys", true), InlineData(@"D:\Roms\Switch", true), InlineData(@"D:\Emulation\BIOS", false), InlineData(@"D:\RetroArch\system", false)]
    public void Switch_folders_are_left_alone(string dir, bool off) => Assert.Equal(off, Backends.OffLimits(dir));

    static readonly List<Recomp> Listed = [new() { Id = "a", Name = "SMS Launcher", System = "nintendo_gamecube" }, new() { Id = "b", Name = "Some Tool" }];
    [Theory, InlineData("SMS Launcher", @"C:\Apps\SMS Launcher.exe", true), InlineData("SMS Launcher", @"C:\Apps\sms-launcher-1.2.3-win.exe", true), InlineData("SMS Launcher", @"C:\Apps\update.exe", false), InlineData("Some Tool", @"C:\Apps\Some Tool.exe", false), InlineData("Sonic", @"C:\Apps\Sonic.exe", false)]
    public void A_program_that_is_a_listed_pc_version_counts_as_a_port(string name, string target, bool yes) => Assert.Equal(yes, RecompService.IsPort(Listed, name, target));
}
