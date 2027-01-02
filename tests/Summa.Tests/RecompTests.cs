using System.IO;
using System.Text;
using System.Text.Json;
using Summa.Core;
using Summa.Library;
using Summa.Recomps;
using Summa.Shell;
using Xunit;



public class RecompTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("uni-recomp").FullName;
    public void Dispose() { try { Directory.Delete(dir, true); } catch { } }
    string File_(string n, string t) { var p = Path.Combine(dir, n); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, t); return p; }

    const string Discs = """
    {"format":1,"inputs":[
      {"id":"disc1","label":"Disc 1","role":"disc","formats":[{"type":"file","extensions":["iso"]}]},
      {"id":"disc2","label":"Disc 2","role":"disc","formats":[{"type":"file","extensions":["iso"]}]},
      {"id":"dlc1","label":"DLC","role":"dlc","optional":true,"formats":[{"type":"file"}]}],
     "start":{"program":["game.exe"],"args":["--a={input:disc1}","--d={input:dlc1}","{data}/x"]},
     "games":[{"id":"one","name":"One","args":["--one"],"inputs":["disc1"]},{"id":"two","name":"Two","args":["--two"],"inputs":["disc2"]}]}
    """;

    [Fact] public void Setup_asks_only_for_what_a_game_of_the_pack_needs()
    {
        var s = Setup.Parse(Discs)!; var none = new Dictionary<string, string>();
        Assert.Equal(["disc1", "dlc1"], s.Asked("one", none).Select(i => i.Id)); Assert.Equal(["disc2", "dlc1"], s.Asked("two", none).Select(i => i.Id)); Assert.Equal(2, s.Inputs[1].DiscNo);
    }
    [Fact] public void Arguments_for_files_that_werent_picked_are_left_out_whole()
    {
        var iso = File_("a b.iso", "x"); var s = Setup.Parse(Discs)!; var at = new Places(dir, new Dictionary<string, string> { ["disc1"] = iso }, "xbox");
        Assert.Equal(["--a=" + iso, Path.Combine(dir, "recompdata") + "/x"], at.Fill(s.Args)); Assert.Null(at.At("{data}/../../evil")); Assert.Null(at.At(@"C:\Windows\x"));
    }
    [Fact] public void Formats_that_need_console_keys_are_dropped_and_a_game_with_nothing_else_is_refused()
    {
        const string t = """{"start":{"program":["g.exe"]},"inputs":[{"id":"game","label":"G","formats":[X{"type":"file","extensions":["nsp"],"requires":["prod"]}]},{"id":"prod","label":"keys","role":"key","formats":[{"type":"file","extensions":["keys"]}]}]}""";
        var both = Setup.Parse(t.Replace("X", """{"type":"folder"},"""))!; Assert.False(both.NeedsKeys); Assert.Single(both.Inputs); Assert.True(both.Inputs[0].Formats.Single().Folder);
        Assert.True(Setup.Parse(t.Replace("X", ""))!.NeedsKeys); Assert.True(Setup.Parse("""{"start":{"program":["g.exe"]},"inputs":[{"id":"k","shared":"switch.prod-keys"}]}""")!.NeedsKeys);
    }
    [Fact] public void The_old_way_of_asking_for_the_game_still_reads()
    {
        var s = Setup.Parse("""{"game":{"kind":"file","label":"ISO","check":{"iso9660":"SLUS_1"}},"start":{"program":"g.exe","args":["{game}"]}}""")!; Assert.Equal("game", s.Inputs.Single().Id); Assert.Equal("SLUS_1", s.Inputs[0].Check.Iso);
        var iso = File_("x.iso", "x"); Assert.Equal([iso], new Places(dir, new Dictionary<string, string> { ["game"] = iso }, "xbox").Fill(s.Args));
    }

    [Fact] public void Toml_keeps_comments_order_and_unknown_keys()
    {
        var p = File_("a.toml", "# mine\nscale = 1 # draw\nname = \"a # b\"\n\n[video]\nvsync = true\n"); var c = new Config(p, "toml");
        Assert.Equal("1", c.Get("scale")); Assert.Equal("\"a # b\"", c.Get("name")); Assert.Equal("true", c.Get("video/vsync")); c.Set("scale", "3"); c.Set("video/hdr", "false"); c.Set("audio/volume", "80"); c.Set("fresh", "1"); c.Save();
        Assert.Equal("# mine\nscale = 3 # draw\nname = \"a # b\"\nfresh = 1\n\n[video]\nvsync = true\nhdr = false\n\n[audio]\nvolume = 80\n", File.ReadAllText(p));
    }
    [Fact] public void Ini_and_json_are_edited_in_their_own_style()
    {
        var p = File_("a.ini", "; c\r\n[Main]\r\nKey=1\r\n"); var c = new Config(p, "ini"); c.Set("main/key", "2"); c.Set("Main/Other", "x"); c.Save(); Assert.Equal("; c\r\n[Main]\r\nKey=2\r\nOther=x\r\n", File.ReadAllText(p));
        var q = File_("a.json", "{\"a\":{\"b\":1},\"z\":\"k\"}"); var j = new Config(q, "json"); Assert.Equal("1", j.Get("a/b")); j.Set("a/b", "2.5"); j.Set("a/c", "\"Auto\""); j.Save(); using var d = JsonDocument.Parse(File.ReadAllText(q)); Assert.Equal(2.5, d.RootElement.GetProperty("a").GetProperty("b").GetDouble()); Assert.Equal("Auto", d.RootElement.GetProperty("a").GetProperty("c").GetString());
        var n = Path.Combine(dir, "sub", "new.ini"); var x = new Config(n, "ini"); Assert.True(x.IsNew); x.Set("k", "1"); x.Save(); Assert.Equal("k=1" + Environment.NewLine, File.ReadAllText(n)); Assert.True(Config.Same("1.0", "1") && Config.Same("\"A\"", "a") && !Config.Same("1", "2"));
    }
    [Theory, InlineData("%g", 1.5, "1.5"), InlineData("%.2f", 1.5, "1.50"), InlineData("%d", 3, "3"), InlineData("%g%%", 80, "80%")] public void Numbers_are_written_the_way_the_project_asks(string f, double v, string want) => Assert.Equal(want, Printf.Num(f, v));

    [Fact] public void Copies_are_told_apart_by_what_is_inside()
    {
        var rom = new byte[0x1000]; new byte[] { 0x80, 0x37, 0x12, 0x40 }.CopyTo(rom, 0); Encoding.ASCII.GetBytes("NKTE").CopyTo(rom, 0x3B); var z = Path.Combine(dir, "backup.z64"); File.WriteAllBytes(z, rom); Assert.Equal("NKTE", Copies.Read(z)!.Text);
        var v = (byte[])rom.Clone(); for (var i = 0; i < v.Length; i += 2) (v[i], v[i + 1]) = (v[i + 1], v[i]); var vp = Path.Combine(dir, "b.v64"); File.WriteAllBytes(vp, v); Assert.Equal("NKTE", Copies.Read(vp)!.Text);
        var gc = new byte[0x440]; Encoding.ASCII.GetBytes("GZLE01").CopyTo(gc, 0); gc[6] = 1; new byte[] { 0xC2, 0x33, 0x9F, 0x3D }.CopyTo(gc, 0x1C); var g = Path.Combine(dir, "g.iso"); File.WriteAllBytes(g, gc); Assert.Equal(new Copies.Id("GZLE01", 2), Copies.Read(g)); Assert.True(Copies.Fits("GZLE01", ["GZL"])); Assert.True(Copies.Fits("SLUS21501", ["SLUS-21501"])); Assert.False(Copies.Fits("GZLE01", ["GM4"]));
        var input = Setup.Parse("""{"start":{"program":["g.exe"]},"inputs":[{"id":"game","label":"G","formats":[{"type":"file","extensions":["z64"]}],"check":{"ids":["NSME"]}}]}""")!.Inputs[0]; Assert.Contains("NKTE", Copies.Problem(input, z)); Assert.Contains(".z64", Copies.Problem(input, g));
    }
    /// <summary>Builds the smallest ISO 9660 image that has a SYSTEM.CNF and a file in a folder.</summary>
    static byte[] Iso()
    {
        var b = new byte[30 * 2048]; void U32(int at, int v) { BitConverter.GetBytes(v).CopyTo(b, at); }
        int Rec(int at, string name, int sector, int size, bool isDir) { var n = name.Length == 0 ? [(byte)0] : Encoding.ASCII.GetBytes(name); var len = 33 + n.Length + (n.Length % 2 == 0 ? 1 : 0); b[at] = (byte)len; U32(at + 2, sector); U32(at + 10, size); b[at + 25] = (byte)(isDir ? 2 : 0); b[at + 32] = (byte)n.Length; n.CopyTo(b, at + 33); return at + len; }
        b[16 * 2048] = 1; Encoding.ASCII.GetBytes("CD001").CopyTo(b, 16 * 2048 + 1); Encoding.ASCII.GetBytes("PLAYSTATION").CopyTo(b, 16 * 2048 + 8); Rec(16 * 2048 + 156, "", 20, 2048, true);
        var at = Rec(20 * 2048, "", 20, 2048, true); var cnf = "BOOT2 = cdrom0:\\SLUS_206.51;1\r\nVER = 1.00\r\n"; at = Rec(at, "SYSTEM.CNF;1", 21, cnf.Length, false); Rec(at, "DATA", 22, 2048, true); Encoding.ASCII.GetBytes(cnf).CopyTo(b, 21 * 2048); at = Rec(22 * 2048, "", 22, 2048, true); Rec(at, "A.TXT;1", 23, 5, false); Encoding.ASCII.GetBytes("hello").CopyTo(b, 23 * 2048); return b;
    }
    [Fact] public void Disc_images_are_read_and_unpacked()
    {
        var p = Path.Combine(dir, "d.iso"); File.WriteAllBytes(p, Iso()); Assert.Equal("SLUS20651", Copies.Read(p)!.Text); using (var d = Disc.Open(p)!) { Assert.NotNull(d.Find("data/a.txt")); Assert.Null(d.Find("nope")); d.Extract(Path.Combine(dir, "out"), _ => { }, default); }
        Assert.Equal("hello", File.ReadAllText(Path.Combine(dir, "out", "DATA", "A.TXT")));
        // The same disc as a raw .bin with a cue sheet.
        var raw = new byte[30 * 2352]; var iso = Iso(); for (var i = 0; i < 30; i++) Array.Copy(iso, i * 2048, raw, i * 2352 + 24, 2048); File.WriteAllBytes(Path.Combine(dir, "t.bin"), raw); var cue = File_("t.cue", "FILE \"t.bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n"); Assert.Equal("SLUS20651", Copies.Read(cue)!.Text); Assert.EndsWith("t.bin", Disc.DataTrack(cue));
        Assert.Equal(~Slow(iso), Copies.Crc(p, null, default)); static uint Slow(byte[] d) { var c = 0xFFFFFFFFu; foreach (var x in d) { c ^= x; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320 : c >> 1; } return c; }
    }
    [Theory, InlineData("a", "a"), InlineData("a b", "\"a b\""), InlineData("C:\\x y\\", "\"C:\\x y\\\\\""), InlineData("a\"b", "\"a\\\"b\"")] public void Command_lines_are_quoted_the_way_windows_reads_them(string a, string want) => Assert.Equal(want, RecompService.Quote(a));

    [Fact] public void The_catalog_index_leaves_out_what_cant_be_installed_here()
    {
        using var d = JsonDocument.Parse("""{"titles":[{"id":"t","pick":"pc:a"}],"apps":[{"id":"a","name":"A Recomp","game":"Game A","origin":"n64","repo":"x/a","tag":"v1","files":{"windows":{"name":"a.zip","sha256":"00","scan":"green"}},"launcher":{"start":{"program":["a.exe"]}}},{"id":"b","name":"B","game":"B","origin":"ps2","repo":"x/b","tag":"v1","files":{"linux":{"name":"b"}}},{"id":"c","name":"C","game":"C","origin":"ps2","repo":"x/c","host":"gitlab","tag":"1","files":{"windows":{"name":"c.zip"}}}]}""");
        var r = Assert.Single(RecompCatalog.Index(d.RootElement)); Assert.Equal("nintendo_64", r.System); Assert.True(r.Easy && r.Pick);
    }
    [Theory, InlineData("Grand Theft Auto VI", true), InlineData("andrewnakas/gtav-recomp", true), InlineData("GTAAdvanceRecomp", true), InlineData("theurbanninja1993-sketch/vcs-recomp", false), InlineData("Gran Turismo 2", false), InlineData("x/gtag-helper", false), InlineData("SimCity 2000", false)]
    public void Rebuilt_gta_games_are_recognized(string name, bool want) => Assert.Equal(want, Summa.Store.Policy.Unlisted(name));
    [Fact] public void A_gta_project_is_known_but_not_offered()
    {
        using var d = JsonDocument.Parse("""{"apps":[{"id":"larp","name":"larp","game":"Grand Theft Auto VI","origin":"xseries","repo":"x/larp","tag":"v1","files":{"windows":{"name":"a.zip"}}}]}""");
        Assert.True(Assert.Single(RecompCatalog.Index(d.RootElement)).Unlisted);
    }
    [Fact] public void Art_with_the_same_words_matches_but_never_a_sequel()
    {
        var map = new[] { "Legend of Zelda, The - Ocarina of Time (USA)", "Gran Turismo 2 (USA)", "Crash Bandicoot - Warped (USA)" }.ToDictionary(Titles.Key, n => new List<string> { n }); Assert.NotNull(ArtService.Closest(map, "Zelda Ocarina of Time Legend")); Assert.Null(ArtService.Closest(map, "Gran Turismo 4")); Assert.Null(ArtService.Closest(map, "Gran Turismo"));
    }

    [Theory]
    [InlineData("The Legend of Zelda: Breath of the Wild", "Breath of the Wild", "Breath of the Wild")]
    [InlineData("The Legend of Zelda: Breath of the Wild", "The Legend of Zelda - Breath of the Wild", "The Legend of Zelda: Breath of the Wild")]
    [InlineData("Resident Evil: Revelations", "Revelations", "Resident Evil: Revelations")]
    public void A_game_filed_without_its_series_name_is_found(string game, string have, string found) => Assert.Equal(found, Editions.Known(game, [Editions.Key(have)]));

    /// <summary>A new install: what RecompLauncher has on this PC joins its console game by itself, and starts from the data RecompLauncher built.</summary>
    [Fact] public async Task Games_from_RecompLauncher_come_along_after_a_scan()
    {
        var (before, theirs) = (Paths.Data, RecompService.TheirFile); Paths.Use(Path.Combine(dir, "data")); RecompService.TheirFile = Path.Combine(dir, "library.json");
        try
        {
            var cache = Path.Combine(Paths.Cache, "recomps"); Directory.CreateDirectory(cache); File.WriteAllText(Path.Combine(cache, "catalog.json"), "{\"apps\":[]}"); Json.Save(Path.Combine(cache, "index-4.json"), new List<Recomp> { new() { Id = "kart", Name = "Racing Port", Game = "Kart Game", System = "nintendo_64", Repo = "x/kart", Tag = "v2" } });
            string Game(string id, string manifest) { var d = Path.Combine(dir, id); Directory.CreateDirectory(d); File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(d, "game.exe")); File.WriteAllText(Path.Combine(d, "recomplauncher.json"), manifest); return d; }
            var kart = Game("kart", """{"name":"Racing Port","start":{"program":["game.exe"],"args":["/d","/c","echo %RECOMPLAUNCHER_DATA%>out.txt"]},"inputs":[{"id":"game","label":"ROM","role":"game","formats":[{"type":"file","extensions":["z64"]}]},{"id":"keys","label":"Keys","role":"key","formats":[{"type":"file","extensions":["keys"]}]}],"prepare":{"program":["game.exe"],"args":[],"label":"Build","done":["{data}/made.json"]}}"""); Directory.CreateDirectory(Path.Combine(kart, "recompdata")); File.WriteAllText(Path.Combine(kart, "recompdata", "made.json"), "{}");
            void Write(string tag, string ready) => File.WriteAllText(RecompService.TheirFile, JsonSerializer.Serialize(new { installed = new Dictionary<string, object> { ["kart"] = new { name = "Racing Port", repo = "x/kart", tag, path = kart, exe = "game.exe", mode = "own", set_up = ready } } })); Write("v2", "v2");
            var set = new Settings(); var lib = new LibraryService(set); var s = new RecompService(lib, set); lib.Add(new Entry { Id = Util.Hash("exe:" + Path.Combine(kart, "game.exe")), Name = "Racing Port", Kind = Kind.Port, Source = "pc", InstallDir = kart, PlaySeconds = 60, Launch = new() { Target = Path.Combine(kart, "game.exe") } });
            await s.Follow(Task.CompletedTask); var e = Assert.Single(lib.All); Assert.Equal(("kart", "nintendo_64", "Kart Game", 60L), (e.Recomp, e.Origin, s.GameOf(e, null), (long)e.PlaySeconds)); Assert.Equal("", s.Missing(e)); Assert.False(s.Have("kart")!.Skipped);
            s.Start(e, new Session { Entry = e }); var o = Path.Combine(kart, "out.txt"); for (var i = 0; i < 50 && !(File.Exists(o) && new FileInfo(o).Length > 0); i++) await Task.Delay(100); await Task.Delay(200); Assert.Equal(Path.Combine(kart, "recompdata"), File.ReadAllText(o).Trim());
            // A newer version that hasn't been built yet: its own window comes first.
            Write("v3", "v2"); await s.Follow(Task.CompletedTask); Assert.True(s.Have("kart")!.Skipped); Assert.Equal("", s.Missing(e)); Write("v3", "v3"); await s.Follow(Task.CompletedTask); Assert.False(s.Have("kart")!.Skipped); Assert.Single(lib.All);
            // Taken out by the player: it stays out until they ask for it.
            await s.Uninstall("kart"); await s.Follow(Task.CompletedTask); Assert.Empty(lib.All); Assert.True(File.Exists(Path.Combine(kart, "game.exe"))); Assert.Equal(1, await s.Adopt()); Assert.Single(lib.All);
        }
        finally { Paths.Use(before); RecompService.TheirFile = theirs; }
    }

    /// <summary>The whole way through with a made-up project: install, find the player's copy, build, start, settings, saves, update, uninstall.</summary>
    [Fact] public async Task A_recomp_goes_from_download_to_playable()
    {
        var before = Paths.Data; Paths.Use(Path.Combine(dir, "data")); Directory.CreateDirectory(Paths.Data); Environment.SetEnvironmentVariable("SUMMA_TEST_RECOMPS", "1");
        try
        {
            var rom = new byte[0x1000]; new byte[] { 0x80, 0x37, 0x12, 0x40 }.CopyTo(rom, 0); Encoding.ASCII.GetBytes("NWRE").CopyTo(rom, 0x3B); var z = Path.Combine(dir, "n64", "Wave Racer (USA).z64"); Directory.CreateDirectory(Path.GetDirectoryName(z)!); File.WriteAllBytes(z, rom);
            var set = new Settings(); var lib = new LibraryService(set); lib.Add(new Entry { Id = "rom1", Name = "Wave Racer", Kind = Kind.Rom, System = "nintendo_64", Source = "rom", Files = [new() { Path = z, Label = "USA" }] });
            var s = new RecompService(lib, set); var r = new Recomp { Id = "wave", Name = "Wave Port", Game = "Wave Racer", System = "nintendo_64", Repo = "x/wave", Tag = "v1", File = "a.zip" };
            string Release(string extra) { var d = Path.Combine(dir, "rel" + extra); Directory.CreateDirectory(d); foreach (var n in new[] { "game.exe", "tool.exe" }) File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(d, n)); File.WriteAllText(Path.Combine(d, "only" + extra + ".dll"), "x"); File.WriteAllText(Path.Combine(d, "run.cmd"), "@echo off\r\necho progress 0.5 Half way\r\nif not exist %1 exit /b 3\r\necho made>%2\\assets.bin\r\n");
                File.WriteAllText(Path.Combine(d, "recomplauncher.json"), """{"start":{"program":["game.exe"],"args":["/d","/c","exit"]},"inputs":[{"id":"game","label":"ROM","role":"game","formats":[{"type":"file","extensions":["z64"]}],"check":{"ids":["NWRE"]}}],"prepare":{"program":["tool.exe"],"args":["/d","/c",".\\run.cmd","{input:game}","{data}"],"label":"Build","done":["{data}/assets.bin"]},"config":[{"id":"main","file":"{data}/c.toml","format":"toml","new":{"a":"1"}}],"settings":[{"id":"q","label":"Q","choices":[{"label":"Low","set":{"a":"1"}},{"label":"High","set":{"a":"2"}}]}],"saves":["{data}/saves"]}"""); return d; }
            s.Settle(r, "v1", Release("1"), true); var e = Assert.Single(lib.All, x => x.Recomp == "wave"); Assert.Equal("nintendo_64", e.Origin); Assert.Equal(z, s.Have("wave")!.Inputs["game"]); Assert.Equal("prepare", s.Missing(e)); Assert.Equal("rom1", s.RomFor(e));
            var x1 = Assert.Throws<LaunchException>(() => s.Start(e, new Session { Entry = e })); Assert.Equal("wave", x1.Setup);
            await s.Build("wave", null); for (var i = 0; i < 100 && s.Jobs.Single() is { Error: null, Stage: not "done" }; i++) await Task.Delay(100); Assert.Null(s.Jobs.Single().Error); Assert.Equal("", s.Missing(e));
            var data = Path.Combine(s.Have("wave")!.Dir, "recompdata"); await s.SetSetting("wave", "q", 1, null); Assert.Contains("a = 2", File.ReadAllText(Path.Combine(data, "c.toml")));
            Directory.CreateDirectory(Path.Combine(data, "saves")); File.WriteAllText(Path.Combine(data, "saves", "1.sav"), "one"); s.Over(e); File.WriteAllText(Path.Combine(data, "saves", "1.sav"), "two"); var kept = Directory.GetFiles(Path.Combine(RecompService.Root, ".saves", "wave"), "*.zip").Single(); await Task.Delay(1100); await s.Restore("wave", null, Path.GetFileName(kept)); Assert.Equal("one", File.ReadAllText(Path.Combine(data, "saves", "1.sav")));
            s.Settle(r, "v2", Release("2"), true); Assert.Equal("one", File.ReadAllText(Path.Combine(data, "saves", "1.sav"))); Assert.False(File.Exists(Path.Combine(s.Have("wave")!.Dir, "only1.dll"))); Assert.Equal("prepare", s.Missing(e)); Assert.Single(lib.All, x => x.Recomp == "wave");
        }
        finally { Paths.Use(before); }
    }

    [Theory]
    [InlineData("Super Smash Bros. Melee (USA) (En,Ja) (v1.00).rvz", true)]
    [InlineData("Super Smash Bros. Melee (USA) (En,Ja) (v1.02).rvz", false)]
    [InlineData("Super Smash Bros. Melee (USA) (Rev 2).iso", false)]
    [InlineData("Super Smash Bros. Melee (Europe).iso", true)]
    [InlineData("melee.iso", false)]
    public void A_copy_that_names_another_version_is_not_picked(string file, bool other)
    {
        var s = Setup.Parse("""{"start":{"program":["a.exe"]},"inputs":[{"id":"game","label":"Disc","role":"game","formats":[{"type":"file","extensions":["iso","rvz"]}],"dumps":[{"name":"Super Smash Bros. Melee (USA) (Rev 2)","size":1459978240,"crc32":"5365c84b"}]}]}""")!;
        Assert.Equal(other, Copies.Other(s.Inputs[0], file));
    }
    [Theory]
    [InlineData("Donkey Kong", "USA", "Donkey Kong Jr. Math", false)]
    [InlineData("Donkey Kong", "USA", "Donkey Kong", true)]
    [InlineData("ActRaiser", "ActRaiser 2 (USA) (Rev 0)", "ActRaiser", false)]
    [InlineData("ActRaiser", "ActRaiser 2 (USA) (Rev 0)", "ActRaiser 2", true)]
    [InlineData("Blackthorne", "Blackthorne (USA), headerless", "Blackthorne", true)]
    [InlineData("Pokémon Black", "", "Pokemon Black Version", true)]
    [InlineData("Castlevania", "", "Castlevania - Dawn of Sorrow", false)]
    public void Only_the_same_game_is_picked(string game, string dump, string have, bool same)
    {
        var s = Setup.Parse("""{"start":{"program":["a.exe"]},"inputs":[{"id":"game","label":"ROM","role":"game","formats":[{"type":"file","extensions":["sfc"]}],"dumps":[{"name":"@","size":1,"crc32":"5365c84b"}]}]}""".Replace("@", dump))!;
        Assert.Equal(same, Copies.Same(s.Inputs[0], game, have));
    }
    [Theory]
    [InlineData("USA", "Super Mario Bros. 2 (E) [!].nes", true)]
    [InlineData("USA", "Super Mario Bros. 2 (U) [!].nes", false)]
    [InlineData("USA", "Super Mario Bros. 2 (USA) (Rev 1).nes", false)]
    [InlineData("USA, Europe (Rev A)", "Zero Tolerance (USA, Europe).nes", false)]
    [InlineData("Japan/USA v1.0", "Super Metroid (Japan, USA).nes", false)]
    [InlineData("Europe", "Tiny Toon (USA, Korea).nes", true)]
    public void A_region_alone_is_understood(string dump, string file, bool other)
    {
        var s = Setup.Parse("""{"start":{"program":["a.exe"]},"inputs":[{"id":"game","label":"ROM","role":"game","formats":[{"type":"file","extensions":["nes"]}],"dumps":[{"name":"@","size":1,"crc32":"5365c84b"}]}]}""".Replace("@", dump))!;
        Assert.Equal(other, Copies.Other(s.Inputs[0], file));
    }
    [Fact] public void A_scanned_copy_of_an_imported_recomp_folds_into_it()
    {
        var before = Paths.Data; Paths.Use(Path.Combine(dir, "fold")); Directory.CreateDirectory(Paths.Data); try
        {
            var lib = new LibraryService(new Settings()); var at = Path.Combine(dir, "melee");
            lib.Add(new Entry { Id = "scan", Name = "Melee", Kind = Kind.Port, Source = "pc", InstallDir = at, Favorite = true, PlaySeconds = 90, Launch = new() { Type = "exe", Target = Path.Combine(at, "a.exe") } });
            lib.Add(new Entry { Id = "else", Name = "Other", Kind = Kind.Game, Source = "pc", InstallDir = at + "2", Launch = new() { Type = "exe", Target = Path.Combine(at + "2", "a.exe") } });
            lib.Add(new Entry { Id = "mine", Name = "Melee Unlocked", Kind = Kind.Port, Source = "recomp", Recomp = "melee", InstallDir = at, Launch = new() { Type = "recomp", Target = Path.Combine(at, "b.bat") } });
            lib.FoldRecomps(); Assert.Null(lib.Get("scan")); Assert.NotNull(lib.Get("else")); Assert.True(lib.Get("mine")!.Favorite); Assert.Equal(90, lib.Get("mine")!.PlaySeconds);
        }
        finally { Paths.Use(before); }
    }
    [Fact] public void A_hands_off_recomp_keeps_only_how_it_starts()
    {
        Setup S(string arg) => Setup.Parse("""{"start":{"program":["a.exe"],"args":["@"]},"inputs":[{"id":"game","label":"ROM","role":"game","formats":[{"type":"file","extensions":["nsp"]}]}],"prepare":{"program":["b.exe"],"done":["x"]}}""".Replace("@", arg))!;
        var s = RecompService.StartOnly(S("--play"), true)!; Assert.Equal(["--play"], s.Args); Assert.Empty(s.Inputs); Assert.Null(s.Prepare);
        Assert.Null(RecompService.StartOnly(S("--play"), false)); Assert.Null(RecompService.StartOnly(S("{input:game}"), true));
    }
    [Theory]
    [InlineData("Diddy Kong Racing (USA) (En,Fr) (Rev A).7z", 1, "us")]
    [InlineData("Mario Kart 64 (E) (V1.0) [!].z64", 0, "eu")]
    [InlineData("Game (USA, Europe).z64", null, null)]
    [InlineData("Wave Race 64.z64", null, null)]
    public void Names_say_which_version(string file, int? rev, string? region) => Assert.Equal((rev, region), Copies.Tags(file));

    /// <summary>Which of a real library's games every real project would be given. Set RECOMP_CATALOG, RECOMP_LIBRARY (a data folder) and RECOMP_REPORT.</summary>
    [Fact] public void Real_projects_find_real_copies()
    {
        if (Environment.GetEnvironmentVariable("RECOMP_CATALOG") is not { } f || Environment.GetEnvironmentVariable("RECOMP_LIBRARY") is not { } real) return;
        var before = Paths.Data; Paths.Use(real); try
        {
            var set = new Settings(); var lib = new LibraryService(set); var s = new RecompService(lib, set); using var d = JsonDocument.Parse(File.ReadAllBytes(f)); var all = RecompCatalog.Index(d.RootElement).ToDictionary(x => x.Id); var o = new List<string>();
            foreach (var a in d.RootElement.GetProperty("apps").EnumerateArray()) if (RecompCatalog.Launcher(a) is { } j && Setup.Read(j) is { NeedsKeys: false } setup && all.GetValueOrDefault(a.GetProperty("id").GetString()!) is { Keys: false } r)
                foreach (var g in setup.Games.Count > 0 ? setup.Games.Select(x => (Pack?)x) : new Pack?[] { null }) foreach (var i in setup.Asked(g?.Id, new Dictionary<string, string>()).Where(i => i.Copy))
                    { var l = s.Candidates(new Copy { Id = r.Id, Game = r.Game, System = r.System }, i, g); if (l.Count > 0) o.Add($"{(l.Any(x => x.Sure && !x.Other) ? "pick" : l[0].Other ? "OTHER" : "ask")}|{r.Id}|{r.System}|{g?.Name ?? r.Game}|{l[0].Name}|{i.Dumps.FirstOrDefault()?.Name}"); }
            if (Environment.GetEnvironmentVariable("RECOMP_REPORT") is { } to) File.WriteAllLines(to, o); Assert.NotEmpty(o);
        }
        finally { Paths.Use(before); }
    }

    /// <summary>Every real setup file, when a copy of the catalog is at hand.</summary>
    [Fact] public void Every_setup_file_in_the_catalog_reads()
    {
        if (Environment.GetEnvironmentVariable("RECOMP_CATALOG") is not { } f) return; using var d = JsonDocument.Parse(File.ReadAllBytes(f)); var l = RecompCatalog.Index(d.RootElement); int n = 0, bad = 0, keys = 0;
        foreach (var a in d.RootElement.GetProperty("apps").EnumerateArray()) if (RecompCatalog.Launcher(a) is { } j) { n++; if (Setup.Read(j) is not { } s) { bad++; continue; } if (s.NeedsKeys) keys++; new Places(dir, new Dictionary<string, string>(), "xbox").Fill(s.Args); }
        Assert.Equal(0, bad); Assert.True(l.Count > 1000 && n > 500 && keys < n / 10);
    }
}
