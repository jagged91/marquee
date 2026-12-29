using System.IO;
using System.IO.Compression;
using System.Text;
using Universal.Core;
using Universal.Emulation;
using Universal.Library;
using Universal.Shell;
using Universal.Store;
using Xunit;

/// <summary>Putting new versions in the place of old ones, and what happens when that goes wrong. Everything is in a folder of its own.</summary>
public class UpdateTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "universal-update-" + Guid.NewGuid().ToString("n")[..8]), app, next; readonly string before = Paths.Data;
    public UpdateTests() { Paths.Use(Path.Combine(dir, "data")); app = Path.Combine(Paths.Data, "apps", "x.emu"); next = Path.Combine(dir, "next"); Directory.CreateDirectory(app); Directory.CreateDirectory(next); }
    public void Dispose() { Paths.Use(before); try { Directory.Delete(dir, true); } catch (IOException) { } }
    static readonly byte[] Real = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "where.exe"));
    static string Put(string root, string rel, string text) { var p = Path.Combine(root, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); return p; }
    static string Exe(string root, string rel, byte[]? b = null) { var p = Path.Combine(root, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, b ?? Real); return p; }
    string Read(string rel) => File.ReadAllText(Path.Combine(app, rel));
    static bool Clean => !Directory.Exists(Path.Combine(Paths.Data, "swap")) || !Directory.EnumerateFileSystemEntries(Path.Combine(Paths.Data, "swap")).Any();

    [Fact]
    public void An_update_replaces_the_program_and_keeps_what_the_player_changed()
    {
        var one = Path.Combine(dir, "one"); Exe(one, "emu.exe"); Put(one, "old.dll", "1"); Put(one, "data.pak", "1"); Put(one, "gone.txt", "1"); Put(one, "emu.ini", "vsync=0"); Put(one, "other.ini", "a=1"); Fit.Replace(one, app, "x/emu");
        Thread.Sleep(20); Put(app, "emu.ini", "vsync=1"); Put(app, @"saves\1.sav", "mine");
        Exe(next, "emu.exe"); Put(next, "data.pak", "2"); Put(next, "emu.ini", "vsync=0;new"); Put(next, "other.ini", "a=2"); Put(next, "new.dll", "2"); Fit.Replace(next, app, "x/emu");
        Assert.Equal(("vsync=1", "a=2", "2", "mine"), (Read("emu.ini"), Read("other.ini"), Read("data.pak"), Read(@"saves\1.sav"))); Assert.True(File.Exists(Path.Combine(app, "new.dll"))); Assert.False(File.Exists(Path.Combine(app, "old.dll"))); Assert.False(File.Exists(Path.Combine(app, "gone.txt"))); Assert.True(Clean);
        var third = Path.Combine(dir, "third"); Put(third, "emu.ini", "vsync=0;newer"); Exe(third, "emu.exe"); Fit.Replace(third, app, "x/emu"); Assert.Equal("vsync=1", Read("emu.ini"));
    }
    [Fact]
    public void Copies_from_before_the_list_keep_settings_that_were_edited_later()
    {
        File.SetCreationTimeUtc(Put(app, "edited.ini", "mine"), DateTime.UtcNow.AddDays(-3)); Put(app, "stock.ini", "old"); Put(next, "edited.ini", "new"); Put(next, "stock.ini", "new");
        Fit.Replace(next, app, "x/emu"); Assert.Equal(("mine", "new"), (Read("edited.ini"), Read("stock.ini")));
    }
    [Fact]
    public void A_swap_that_fails_halfway_puts_everything_back()
    {
        Put(app, "a.dll", "old"); Put(app, "b.dll", "old"); Put(app, "z.dll", "old"); Put(next, "a.dll", "new"); Put(next, "b.dll", "new"); Put(next, @"sub\c.dll", "new");
        Assert.Throws<IOException>(() => Fit.Replace(next, app, "x/emu", null, () => throw new IOException("no"))); Assert.Equal(("old", "old"), (Read("a.dll"), Read("b.dll"))); Assert.False(File.Exists(Path.Combine(app, @"sub\c.dll"))); Assert.True(Clean); Assert.Null(Fit.Shipped("x/emu"));
        // One file held open by something else stops all of it.
        Put(next, "a.dll", "new"); Put(next, "b.dll", "new"); using (File.Open(Path.Combine(app, "b.dll"), FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.ThrowsAny<Exception>(() => Fit.Replace(next, app, "x/emu")); Assert.Equal(("old", "old"), (Read("a.dll"), Read("b.dll"))); Assert.True(Clean);
    }
    [Fact]
    public void A_swap_cut_off_by_a_crash_is_undone_on_the_next_start()
    {
        Put(app, "a.dll", "old"); Put(app, "b.dll", "old"); var at = Path.Combine(Paths.Data, "swap", "dead"); Put(at, @"old\a.dll", "old"); Put(app, "a.dll", "new"); Put(app, "n.dll", "new"); Put(at, "journal", $"{app}\r\n=a.dll\r\n+n.dll\r\n=b.dll\r\n"); // b.dll was written down but not moved yet
        Put(Path.Combine(Paths.Cache, "install", "abc"), "half.zip", "x"); Swap.Recover(); Assert.Equal(("old", "old"), (Read("a.dll"), Read("b.dll"))); Assert.False(File.Exists(Path.Combine(app, "n.dll"))); Assert.True(Clean); Assert.Empty(Directory.GetDirectories(Path.Combine(Paths.Cache, "install")));
    }
    [Fact]
    public void A_finished_swap_is_not_undone()
    {
        Put(app, "a.dll", "new"); Put(Path.Combine(Paths.Data, "swap", "done"), @"old\a.dll", "old"); Swap.Recover(); Assert.Equal("new", Read("a.dll")); Assert.True(Clean);
    }
    [Fact]
    public void A_folder_may_become_a_file_and_a_file_a_folder()
    {
        var one = Path.Combine(dir, "one"); Put(one, @"fx\a.shader\a.fs", "1"); Put(one, @"fx\b.shader\b.fs", "1"); Put(one, "lib", "1"); Fit.Replace(one, app, "x/emu"); Put(app, @"fx\b.shader\mine.fs", "mine");
        void Fill() { Put(next, @"fx\a.shader", "2"); Put(next, @"fx\b.shader", "2"); Put(next, @"lib\x.txt", "2"); }
        Fill(); Assert.Throws<IOException>(() => Fit.Replace(next, app, "x/emu", null, () => throw new IOException("no"))); Assert.Equal(("1", "1", "mine", "1"), (Read(@"fx\a.shader\a.fs"), Read(@"fx\b.shader\b.fs"), Read(@"fx\b.shader\mine.fs"), Read("lib"))); Assert.False(Directory.Exists(Path.Combine(app, @"fx\b.shader.old"))); Assert.True(Clean);
        Fill(); Fit.Replace(next, app, "x/emu"); Assert.Equal(("2", "2", "mine", "2"), (Read(@"fx\a.shader"), Read(@"fx\b.shader"), Read(@"fx\b.shader.old\mine.fs"), Read(@"lib\x.txt"))); Assert.False(Directory.Exists(Path.Combine(app, @"fx\a.shader.old"))); Assert.True(Clean);
    }
    [Fact]
    public void Nothing_is_written_outside_the_folder() { using var s = new Swap(app); Assert.Throws<IOException>(() => s.Put(Put(next, "x", "1"), @"..\evil.dll")); Assert.False(File.Exists(Path.Combine(app, "..", "evil.dll"))); }

    [Fact]
    public void Only_a_whole_program_in_the_same_place_may_take_over()
    {
        Exe(app, "emu.exe"); string Go(string? rx = null) => Fit.Check(next, app, "emu.exe", rx, "Emu"); void Reset() { Directory.Delete(next, true); Directory.CreateDirectory(next); }
        Put(next, "readme.txt", "x"); Assert.Contains("doesn't have its program", Assert.Throws<IOException>(() => Go()).Message);
        Exe(next, "emu.exe"); Assert.Equal("emu.exe", Go());
        Exe(next, "emu.exe", Real[..(Real.Length / 2)]); Assert.Contains("cut short", Assert.Throws<IOException>(() => Go()).Message);
        Put(next, "emu.exe", "<html>Not found</html>"); Assert.Contains("isn't a Windows program", Assert.Throws<IOException>(() => Go()).Message);
        var arm = (byte[])Real.Clone(); var pe = BitConverter.ToInt32(arm, 60); arm[pe + 4] = 0x64; arm[pe + 5] = 0xAA; Exe(next, "emu.exe", arm); Assert.Contains("different kind of PC", Assert.Throws<IOException>(() => Go()).Message);
        Exe(next, "emu.exe"); Exe(next, "core.dll", Real[..(Real.Length / 2)]); Assert.Contains("core.dll", Assert.Throws<IOException>(() => Go()).Message);
        Reset(); Exe(next, "emu-2.exe"); Assert.Equal("emu-2.exe", Go(@"^emu.*\.exe$")); Reset(); Exe(next, @"bin\emu.exe"); Assert.Contains("laid out differently", Assert.Throws<IOException>(() => Go(@"^emu\.exe$")).Message);
    }
    [Fact]
    public void A_running_program_is_not_replaced()
    {
        var exe = Path.Combine(app, "ping.exe"); File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe); Fit.Idle(app, "Emu");
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 20 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try { Assert.Contains("is running", Assert.Throws<IOException>(() => Fit.Idle(app, "Emu")).Message); } finally { p.Kill(); p.WaitForExit(); }
    }

    [Fact]
    public void A_damaged_archive_is_refused()
    {
        var f = Path.Combine(dir, "a.zip"); using (var z = ZipFile.Open(f, ZipArchiveMode.Create)) { using var w = new StreamWriter(z.CreateEntry("emu.txt", CompressionLevel.NoCompression).Open()); w.Write(new string('A', 5000)); }
        StoreService.Extract(f, next, default); Assert.Equal(5000, new FileInfo(Path.Combine(next, "emu.txt")).Length); var b = File.ReadAllBytes(f); b[2000] ^= 0xFF; File.WriteAllBytes(f, b); Assert.Contains("damaged", Assert.Throws<IOException>(() => StoreService.Extract(f, next, default)).Message);
    }

    [Theory]
    [InlineData("mGBA-0.10.5-win64.7z", "mGBA-0.11.0-win64.7z", true)]
    [InlineData("mGBA-0.10.5-win64.7z", "mGBA-0.11.0-win32.7z", false)]
    [InlineData("vita3k-4819-e6650148d-windows-x86_64.7z", "vita3k-4822-0a11b2c3d-windows-x86_64.7z", true)]
    [InlineData("pcsx2-v2.9.270-windows-x64-Qt.7z", "pcsx2-v2.10.1-windows-x64-Qt.7z", true)]
    [InlineData("pcsx2-v2.9.270-windows-x64-Qt.7z", "pcsx2-v2.10.1-windows-x64-Qt-symbols.7z", false)]
    [InlineData("C-Dogs.SDL-2.5.0-win32.zip", "C-Dogs.SDL-2.6.0-win32.zip", true)]
    public void The_same_download_is_found_in_the_next_release(string was, string now, bool same) => Assert.Equal(same, StoreService.Like([new(now, "", 1, null)], was) != null);

    [Theory]
    [InlineData("2.18.10", "2.18.9", true)]
    [InlineData("v2026.1227.43211", "2026.914.233613", true)]
    [InlineData("2.18.9", "2.18.9.0", false)]
    [InlineData("nightly", "1.0", false)]
    [InlineData("2.0", null, false)]
    public void Versions_compare_as_numbers(string a, string? b, bool later) => Assert.Equal(later, Updater.Later(a, b));

    [Fact]
    public void A_copy_of_Universal_must_be_whole_and_say_the_right_version()
    {
        Assert.Contains("Universal.exe", StoreService.Unfit(next, "v1.0")); Exe(next, "Universal.exe"); Exe(next, "Universal.dll"); Put(next, @"data\catalog.json", "[]"); Put(next, @"data\systems.json", "[]");
        Assert.Contains("not v0.0.1", StoreService.Unfit(next, "v0.0.1")); Exe(next, "Universal.dll", File.ReadAllBytes(typeof(StoreService).Assembly.Location)); Assert.Null(StoreService.Unfit(next, "v" + typeof(StoreService).Assembly.GetName().Version!.ToString(3)));
    }
    [Fact]
    public void An_addon_keeps_its_own_files_through_an_update()
    {
        var a = new AddOns(new Settings()); string Zip(string n, string v) { var z = Path.Combine(dir, n); Put(z, @"p\addon.json", $$"""{"name":"Y","version":"{{v}}"}"""); Put(z, @"p\run.ps1", v); return z; }
        a.Put("me/p", Zip("z1", "1"), "v1"); var at = Path.Combine(AddOns.Root, "me.p"); Put(at, "cache.json", "mine"); Thread.Sleep(20); a.Put("me/p", Zip("z2", "2"), "v2"); Assert.Equal(("2", "mine"), (File.ReadAllText(Path.Combine(at, "run.ps1")), File.ReadAllText(Path.Combine(at, "cache.json")))); Assert.Equal(("v2", "2"), (a.All.Single().Tag, a.All.Single().Version));
    }
}
