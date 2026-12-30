using System.IO;
using System.Text;
using System.Text.Json;
using Universal;
using Universal.Core;
using Universal.Library;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // the data folder is one per process

/// <summary>Owned games, details, scripts, add-ons and backups. Everything runs on made-up files in a folder of its own.</summary>
public class ParityTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "universal-parity-" + Guid.NewGuid().ToString("n")[..8]); readonly string before = Paths.Data;
    /// <summary>A game that stands still has to move again even when Universal went away in between.</summary>
    [Fact]
    public void Lets_a_held_game_go_after_a_crash()
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        bool Still() { using var q = System.Diagnostics.Process.GetProcessById(p.Id); return q.Threads.Cast<System.Diagnostics.ProcessThread>().All(t => t.ThreadState == System.Diagnostics.ThreadState.Wait && t.WaitReason == System.Diagnostics.ThreadWaitReason.Suspended); }
        try
        {
            Thread.Sleep(300); Assert.False(Still()); Universal.Shell.Held.Take([(uint)p.Id]); Assert.True(Universal.Shell.Held.Is((uint)p.Id)); Assert.True(Still()); Assert.True(File.Exists(Path.Combine(Paths.Data, "held.json")));
            Universal.Shell.Held.ReleaseSaved(); Assert.False(Still()); Assert.False(File.Exists(Path.Combine(Paths.Data, "held.json")));
            Universal.Shell.Held.Release();
        }
        finally { p.Kill(); }
    }
    public ParityTests() { Directory.CreateDirectory(dir); Paths.Use(Path.Combine(dir, "data")); Directory.CreateDirectory(Paths.Data); }
    public void Dispose() { Paths.Use(before); try { Directory.Delete(dir, true); } catch (IOException) { } }
    string Put(string rel, string text) { var p = Path.Combine(dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); return p; }
    string Db(string name, params string[] sql) { var p = Path.Combine(dir, name); foreach (var s in sql) Sqlite.Query(p, s, true); return p; }
    static Entry Game(string id, string name) => new() { Id = id, Name = name, Kind = Kind.Game, Source = "steam", Launch = new() { Type = "uri", Target = "x" } };

    // ---------- owned games ----------
    [Fact]
    public void Steam_play_time_reads_only_the_apps_list()
    {
        const string t = """
        "UserLocalConfigStore" { "friends" { "1" { "name" "a \"b\" {" } } "Software" { "Valve" { "Steam" { "apps" {
          "570" { "LastPlayed" "1700000000" "Playtime" "125" "cloud" { "Playtime" "9" } }
          "10" { "LastPlayed" "0" }
          "228980" { "Playtime" "0" }
        } "other" { "7" { "Playtime" "5" } } } } } }
        """;
        var one = Assert.Single(Owned.ParseTimes(t)); Assert.Equal(("570", 7500L), (one.Id, one.Seconds)); Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000).LocalDateTime, one.Last);
    }
    [Fact]
    public void Epic_skips_addons_and_engines()
    {
        string Item(string title, string app, string cat, string main) => $$"""{"id":"i","namespace":"ns","title":"{{title}}","description":"","developer":"Dev","categories":[{"path":"{{cat}}"}],"mainGameItem":{{main}},"releaseInfo":[{"appId":"{{app}}"}],"keyImages":[{"type":"DieselGameBoxTall","url":"https://x/c.jpg"}]}""";
        var f = Put("catcache.bin", Convert.ToBase64String(Encoding.UTF8.GetBytes("[" + string.Join(',', Item("Real", "a1", "games", """{"id":""}"""), Item("Extra", "a2", "games", """{"id":"i"}"""), Item("Tool", "a3", "software", "null")) + "]")));
        var e = Assert.Single(Owned.Epic(f)); Assert.Equal(("Real", false, "com.epicgames.launcher://apps/ns%3Ai%3Aa1?action=install"), (e.Name, e.Installed, e.InstallUri)); Assert.Equal("https://x/c.jpg", Owned.Seeds[e.Id].Cover);
    }
    [Fact]
    public void Gog_reads_titles_details_and_time()
    {
        var db = Db("galaxy.db", "create table GamePieceTypes(id, type)", "insert into GamePieceTypes values (1,'title'),(2,'summary'),(3,'meta')", "create table GamePieces(releaseKey, gamePieceTypeId, value)", "create table LibraryReleases(releaseKey)", "create table ReleaseProperties(releaseKey, isDlc)", "create table GameTimes(releaseKey, minutesInGame)",
            "insert into LibraryReleases values ('gog_1'),('gog_2'),('steam_3')", "insert into ReleaseProperties values ('gog_2',1)", "insert into GameTimes values ('gog_1',30)",
            "insert into GamePieces values ('gog_1',1,'{\"title\":\"One\"}'),('gog_1',2,'{\"summary\":\"About one\"}'),('gog_1',3,'{\"genres\":[\"RPG\"],\"releaseDate\":946684800}'),('gog_2',1,'{\"title\":\"DLC\"}'),('steam_3',1,'{\"title\":\"Other\"}')");
        var e = Assert.Single(Owned.Gog(db)); Assert.Equal(("One", 1800L), (e.Name, e.StorePlay)); var m = Owned.Seeds[e.Id]; Assert.Equal(("About one", "RPG", "2000-01-01"), (m.About, m.Genres![0], m.Released));
    }
    [Fact]
    public void Ubisoft_reads_records_and_skips_extras()
    {
        byte[] Rec(int id, string y) { var t = Encoding.UTF8.GetBytes(y); byte[] V(int n) { var l = new List<byte>(); do { var b = (byte)(n & 127); n >>= 7; l.Add(n > 0 ? (byte)(b | 128) : b); } while (n > 0); return [.. l]; } byte[] body = [0x08, .. V(id), 0x10, .. V(id), 0x1A, .. V(t.Length), .. t]; return [0x0A, .. V(body.Length), .. body]; }
        var f = Path.Combine(dir, "configurations"); File.WriteAllBytes(f, [.. Rec(1843, "root:\n  name: l1\n  start_game:\n    online:\nlocalizations:\n  default:\n    l1: Rainbow Six Siege\n"), .. Rec(300, "root:\n  name: Pack\n  is_dlc: yes\n  start_game:\n"), .. Rec(4, "root:\n  name: Soundtrack\n")]);
        var e = Assert.Single(Owned.Ubisoft(f)); Assert.Equal(("Rainbow Six Siege", "uplay://launch/1843/0"), (e.Name, e.Launch.Target));
    }
    [Fact]
    public void Amazon_lists_installed_and_owned_once()
    {
        var at = Directory.CreateDirectory(Path.Combine(dir, "g")).FullName;
        Db("GameInstallInfo.sqlite", "create table DbSet(Id, ProductTitle, InstallDirectory, Installed)", $"insert into DbSet values ('a','Here','{at}',1)"); Db("GameProductInfo.sqlite", "create table DbSet(Id, ProductIdStr, ProductTitle)", "insert into DbSet values ('1','a','Here'),('2','b','Not here')");
        Assert.Equal([("Here", true), ("Not here", false)], Owned.Amazon(dir).Select(e => (e.Name, e.Installed)));
    }
    [Fact]
    public void Itch_and_humble()
    {
        var db = Db("butler.db", "create table games(id, title, short_text, cover_url, published_at, classification)", "create table caves(id, game_id, seconds_run, custom_install_folder, install_folder_name, install_location_id)", "create table install_locations(id, path)", "create table download_keys(game_id)",
            "insert into games values (1,'Played','','','2020-05-05T00:00:00Z','game'),(2,'Bought','','','','game'),(3,'Seen','','','','game'),(4,'Book','','','','book')", "insert into caves values ('c1',1,60,'','f','l')", "insert into download_keys values (2),(4)");
        Assert.Equal([("Played", true, 60L), ("Bought", false, 0L)], Owned.Itch(db).OrderByDescending(e => e.Installed).Select(e => (e.Name, e.Installed, e.StorePlay)));
        var h = Put("config.json", """{"game-collection-4":[{"machineName":"m","gameName":"H","status":"available","description":"<p>Hi &amp; bye</p>"},{"gameName":"broken"}]}"""); var e = Assert.Single(Owned.Humble(h)); Assert.False(e.Installed); Assert.Equal("Hi & bye", Owned.Seeds[e.Id].About);
    }

    // ---------- details ----------
    [Fact]
    public void Libretro_facts_and_genres()
    {
        var d = MetaService.ParseDat("clrmamepro (\n name \"Nintendo - SNES\"\n)\ngame (\n comment \"Some Game, The (USA)\"\n genre \"Beat'em Up / Role playing\"\n)\n"); Assert.Equal("Beat'em Up / Role playing", Assert.Single(d).Value);
        Assert.Contains("RPG", MetaService.Genre("Beat'em Up / Role playing")); Assert.Equal(MetaService.Genre("Beat 'em Up"), MetaService.Genre("Beat'em Up"));
    }
    [Fact]
    public void Steam_details_are_sorted_into_genres_and_tags()
    {
        using var j = JsonDocument.Parse("""{"tagids":[1,2,99],"basic_info":{"short_description":"A &amp; B","developers":[{"name":"Dev"}],"publishers":[{"name":"Pub"}],"franchises":[{"name":"Dev"},{"name":"Saga"}]},"release":{"steam_release_date":1700000000,"original_release_date":946684800},"categories":{"feature_categoryids":[22]}}""");
        var m = SteamStore.Read("5", j.RootElement, new() { [1] = "Strategy", [2] = "Funny" }); Assert.Equal(("A & B", "Strategy", "Funny", "2000-01-01", "Saga"), (m.About, Assert.Single(m.Genres!), Assert.Single(m.Tags!), m.Released, Assert.Single(m.Series!))); Assert.Null(m.Critic);
        using var bare = JsonDocument.Parse("{}"); Assert.Null(SteamStore.Read("5", bare.RootElement, []).About);
    }
    [Fact]
    public void Players_edits_win_and_credit_follows_the_text()
    {
        var a = new Meta { Genres = ["A"], From = "One" }; var b = new Meta { Genres = ["B"], About = "text", From = "Two" };
        var gaps = a.With(b); Assert.Equal(("A", "text", "Two"), (gaps.Genres![0], gaps.About, gaps.From)); Assert.Equal("B", a.With(b, true).Genres![0]); Assert.Null(a.About);
    }

    // ---------- library ----------
    [Fact]
    public void Removed_games_stay_out_and_come_back_with_everything()
    {
        var s = new Settings(); var l = new LibraryService(s); l.Merge([Game("a", "A"), Game("b", "B")], _ => false); l.Update("a", e => { e.Notes = "n"; e.PlaySeconds = 60; });
        l.Banish(["a"]); l.Merge([Game("a", "A"), Game("b", "B")], _ => false); Assert.Equal("b", Assert.Single(l.All).Id);
        s.Removed.Clear(); l = new LibraryService(s); l.Merge([Game("a", "A")], _ => false); Assert.Equal(("n", 60L), (l.Get("a")!.Notes, l.Get("a")!.PlaySeconds));
    }
    [Fact]
    public void Uninstalling_keeps_what_the_player_wrote()
    {
        var l = new LibraryService(new Settings()); l.Merge([Game("a", "A")], _ => false); l.Update("a", e => { e.Status = "Playing"; e.Edits = new() { Released = "1999" }; }); var gone = Game("a", "A"); gone.Installed = false;
        l.Merge([gone], _ => false); var e = l.Get("a")!; Assert.Equal((false, "Playing", "1999"), (e.Installed, e.Status, e.Edits!.Released)); l.Merge([], _ => false); Assert.Empty(l.All); l.Merge([Game("a", "A")], _ => false); Assert.Equal("Playing", l.Get("a")!.Status);
    }

    // ---------- starting ----------
    [Fact]
    public void Placeholders_are_filled()
    {
        var e = Game("a", "Name"); e.InstallDir = @"C:\Games\Thing\"; e.Files = [new() { Path = @"D:\r\Mario (USA).sfc" }];
        Assert.Equal(@"-d Thing Mario (USA) D:\r {Unknown} Name", Launcher.Expand("-d {InstallDirName} {ImageNameNoExt} {ImageDir} {Unknown} {Name}", e)); Assert.Equal("", Launcher.Expand(null, e));
    }
    [Fact]
    public void Commands_are_files_with_or_without_quotes()
    {
        var f = Put(@"a b\tool x.bat", ""); Assert.Equal((f, "-x 1"), Around.Split($"\"{f}\" -x 1")); Assert.Equal((f, "-x 1"), Around.Split($"{f} -x 1")); Assert.Equal((f, ""), Around.Split(f)); Assert.Equal((null, ""), Around.Split("Write-Host hi"));
    }
    [Fact]
    public void A_games_name_cannot_run_as_a_script()
    {
        var o = Path.Combine(dir, "out.txt"); var bad = Path.Combine(dir, "bad.txt"); var e = Game("a", $"x'; Set-Content '{bad}' 1; $(Set-Content '{bad}' 2) \"& é");
        using var p = Around.Start($"Set-Content -Encoding utf8 '{o}' $Game.Name", Around.Facts(e, "before")); p!.WaitForExit(20000); Assert.False(File.Exists(bad)); Assert.Equal(e.Name, File.ReadAllText(o).Trim());
    }
    [Theory]
    [InlineData("start 0123456789abcdef", "--start", "0123456789abcdef")]
    [InlineData("show 0123456789abcdef", "marquee://show/0123456789abcdef/")]
    [InlineData("show 0123456789abcdef", "universal://show/0123456789abcdef")]
    [InlineData(null, "universal://delete/0123456789abcdef")]
    [InlineData(null, "marquee://start/0123456789abcdef/../x")]
    [InlineData(null, "--start", "nonsense")]
    public void Only_known_links_do_anything(string? want, params string[] args) => Assert.Equal(want, Host.ParseCommand(args));

    // ---------- add-ons and backups ----------
    [Fact]
    public void Addons_give_games_and_stay_in_their_folder()
    {
        Put(@"data\addons\me.x\addon.json", """{"name":"X","theme":"../../settings.json","library":"g.ps1"}"""); Put(@"data\addons\me.x\g.ps1", """'[{"id":"1","name":"Pokémon","target":"https://x/","played":5},{"id":"","name":"no id"}]'"""); Put(@"data\settings.json", "{}");
        var s = new Settings(); var a = new AddOns(s); Assert.Null(Assert.Single(a.All).Theme); Assert.Empty(a.Games()); s.AddOns.Add("me.x"); var g = Assert.Single(a.Games()); Assert.Equal(("Pokémon", "X", 5L), (g.Name, g.Source, g.StorePlay));
        AddOns.Safe = true; try { Assert.Empty(a.Games()); } finally { AddOns.Safe = false; }
    }
    [Fact]
    public void An_addon_is_named_after_its_project()
    {
        Put(@"zip\proj-main\addon.json", """{"name":"Y"}"""); Put(@"zip\proj-main\sub\f.txt", "1"); var a = new AddOns(new Settings()).Put("Me/Proj", Path.Combine(dir, "zip"));
        Assert.Equal(("me.proj", "Me/Proj"), (a.Id, a.Repo)); Assert.True(File.Exists(Path.Combine(AddOns.Root, "me.proj", "sub", "f.txt"))); Directory.CreateDirectory(Path.Combine(dir, "none")); Assert.Throws<IOException>(() => new AddOns(new Settings()).Put("a/b", Path.Combine(dir, "none")));
    }
    [Fact]
    public void Backups_go_there_and_back()
    {
        var s = new Settings(); Put(@"data\library.json", "[1]"); Put(@"data\art\ab\x-own-cover.png", "mine"); Put(@"data\art\ab\x-cover.png", "theirs"); var f = Upkeep.Backup(s);
        Put(@"data\library.json", "[2]"); File.Delete(Path.Combine(dir, @"data\art\ab\x-own-cover.png")); Upkeep.PlanRestore(s, Path.GetFileName(f)); Assert.Equal("[2]", File.ReadAllText(Path.Combine(Paths.Data, "library.json"))); Upkeep.RestoreIfPlanned();
        Assert.Equal("[1]", File.ReadAllText(Path.Combine(Paths.Data, "library.json"))); Assert.Equal("mine", File.ReadAllText(Path.Combine(dir, @"data\art\ab\x-own-cover.png"))); Assert.Throws<IOException>(() => Upkeep.PlanRestore(s, "../../x.zip"));
    }
    [Fact]
    public void A_backup_cannot_write_outside_the_data_folder()
    {
        using (var z = System.IO.Compression.ZipFile.Open(Path.Combine(Paths.Data, "restore.zip"), System.IO.Compression.ZipArchiveMode.Create)) foreach (var n in new[] { "art/../../evil.txt", "other.txt", "library.json" }) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write("x"); }
        Upkeep.RestoreIfPlanned(); Assert.False(File.Exists(Path.Combine(dir, "evil.txt"))); Assert.False(File.Exists(Path.Combine(Paths.Data, "other.txt"))); Assert.True(File.Exists(Path.Combine(Paths.Data, "library.json")));
    }
}
