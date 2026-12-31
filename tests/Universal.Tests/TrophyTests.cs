using System.IO;
using System.Text;
using System.Text.Json;
using Universal.Core;
using Universal.Emulation;
using Universal.Input;
using Universal.Library;
using Xunit;

public class TrophyTests
{
    // ---------- Steam's own records ----------
    static byte[] Bin(object o) { using var m = new MemoryStream(); void T(string s) { m.Write(Encoding.UTF8.GetBytes(s)); m.WriteByte(0); } void D(Dictionary<string, object> d) { foreach (var (k, v) in d) { m.WriteByte((byte)(v is Dictionary<string, object> ? 0 : v is string ? 1 : 2)); T(k); if (v is Dictionary<string, object> x) D(x); else if (v is string s) T(s); else m.Write(BitConverter.GetBytes((int)v)); } m.WriteByte(8); } D((Dictionary<string, object>)o); return m.ToArray(); }
    static Dictionary<string, object> O(params (string, object)[] l) => l.ToDictionary(x => x.Item1, x => x.Item2);
    static readonly string Icon = new string('a', 40) + ".jpg", Gray = new string('b', 40) + ".jpg";
    static readonly Dictionary<string, object> Schema = Trophies.Values(Bin(O(("10", O(("stats", O(("1", O(("bits", O(
        ("0", O(("name", "WIN"), ("display", O(("name", O(("english", "First win"), ("german", "Erster Sieg"))), ("desc", O(("english", "Win once"))), ("icon", Icon), ("icon_gray", Gray))))),
        ("1", O(("name", "ALL"), ("display", O(("name", O(("english", "Everything"))), ("hidden", "1"), ("icon", Icon), ("icon_gray", Gray))))),
        ("2", O(("name", "OLD"), ("display", O(("name", "Plain"))))))))))))))))!;
    static Dictionary<string, object> Mine(int bits, int at) => Trophies.Values(Bin(O(("cache", O(("crc", 5), ("1", O(("data", bits), ("AchievementTimes", O(("0", at))))))))))!;

    [Fact] public void SteamsRecordsSayWhatIsUnlocked()
    {
        var got = Trophies.Got(Schema, Mine(0b101, 1755923546)); Assert.Equal(["OLD", "WIN"], got.Keys.Order()); Assert.Null(got["OLD"]); Assert.Equal(1755923546, new DateTimeOffset(got["WIN"]!.Value).ToUnixTimeSeconds());
    }
    [Fact] public void TheWholeListComesInThePlayersLanguage()
    {
        var sum = new Trophies.Set("10", 3, 0, [new("First win", null, false, null, 41.5, null, 0, 0, "WIN"), new("Everything", null, false, null, 2, null, 3, 10, "ALL")]); var s = Trophies.Join("10", Schema, Mine(1, 1755923546), sum, "german")!;
        Assert.Equal((3, 1), (s.Total, s.Got)); Assert.Equal(["Erster Sieg", "Everything", "Plain"], s.List.Select(o => o.Name)); Assert.Equal("Win once", s.List[0].About); Assert.Equal(41.5, s.List[0].Share); Assert.EndsWith(Icon, s.List[0].Pic); Assert.EndsWith(Gray, s.List[1].Pic); Assert.True(s.List[1].Secret); Assert.Equal((3d, 10d), (s.List[1].Done, s.List[1].Goal));
    }
    [Fact] public void WithoutRecordsTheSummaryHasToDo() { var sum = new Trophies.Set("10", 1, 1, []); Assert.Same(sum, Trophies.Join("10", null, null, sum, "english")); Assert.Null(Trophies.Join("10", null, null, null, "english")); }
    [Fact] public void AHalfWrittenFileIsNoFile() { var b = Bin(O(("cache", O(("1", O(("data", 1))))))); for (var n = 0; n < b.Length - 2; n++) Assert.Null(Trophies.Values(b[..n])); Assert.Null(Trophies.Values([200, 1, 2, 3])); }
    [Fact] public void OnlyWhatHappensNowIsNews()
    {
        var start = DateTime.Now; Assert.Equal(["B", "C"], Unlocks.Fresh(new() { ["A"] = start.AddDays(-3) }, new() { ["A"] = start.AddDays(-3), ["C"] = start.AddMinutes(9), ["B"] = start.AddMinutes(2), ["Elsewhere"] = start.AddDays(-1) }, start));
        Assert.Empty(Unlocks.Fresh([], new() { ["Undated"] = null }, start)); Assert.Equal(["Undated"], Unlocks.Fresh(new() { ["A"] = null }, new() { ["A"] = null, ["Undated"] = null }, start));
    }

    // ---------- Xbox ----------
    const string Page = """[{"id":"1","name":"Start","gamerscore":5,"isSecret":false,"isUnlocked":true,"description":{"locked":"Do it","unlocked":"Did it"},"imageUrl":"http://x.example/a.png","requirements":[{"current":7,"target":5}],"timeUnlocked":"2021-01-15T05:06:26.276Z","rarity":{"currentPercentage":51.39},"title":{"id":"77","name":"Game®"}},{"id":"2","name":"Hush","gamerscore":50,"isSecret":true,"isUnlocked":false,"description":{"locked":"","unlocked":"x"},"requirements":[{"current":"3","target":"9"}],"timeUnlocked":"0001-01-01T00:00:00Z"}]""";
    [Fact] public void TheXboxAppsPagesAreRead()
    {
        var all = XboxTrophies.Read([("achievements_1_77", Page), ("achievements_2_77", Page.Replace("\"isUnlocked\":true", "\"isUnlocked\":false")), ("titleInfo_1_77", """{"name":"Game","displayImage":"http://x.example/b.png"}"""), ("achievements_1_78", "not json"), ("achievements_1_79", "[]"), ("userStats_1_77", "[]")]);
        var s = Assert.Single(all).Value; Assert.Equal(("xbox:77", "Game", "https://x.example/b.png", 2, 1), (s.Key, s.Name, s.Pic, s.Total, s.Got)); var o = s.List[0]; Assert.Equal(("Start", "Did it", 5, 51.39, "https://x.example/a.png"), (o.Name, o.About, o.Worth, o.Share, o.Pic)); Assert.Equal(2021, o.At!.Value.Year);
        Assert.True(s.List[1].Secret); Assert.Null(s.List[1].At); Assert.Equal((3d, 9d), (s.List[1].Done, s.List[1].Goal));
    }
    [Theory] [InlineData("<Game><TitleId>6C77ECB5</TitleId></Game>", "1819798709")] [InlineData("<Game/>", null)] [InlineData("<Game><TitleId>FFFFFFFFF</TitleId></Game>", null)] [InlineData("broken", null)]
    public void AnInstalledGameKnowsItsNumber(string xml, string? title) { var d = Directory.CreateTempSubdirectory("uni"); try { File.WriteAllText(Path.Combine(d.FullName, "MicrosoftGame.config"), xml); Assert.Equal(title, XboxTrophies.TitleOf(d.FullName)); } finally { d.Delete(true); } }

    // ---------- RetroAchievements ----------
    [Theory]
    [InlineData("[INFO] [RCHEEVOS]: Identified game: 10078 \"Mario Kart 64\" (3a67d9986f54eb282924fca4cd5f6dff)", "game", "10078", "")]
    [InlineData("[INFO] [RCHEEVOS]: Awarding achievement 4312: It's-a me!", "won", "4312", "It's-a me!")]
    [InlineData("[   12.3456] Achievements: Awarding achievement 9: Two: words\u001b[0m", "won", "9", "Two: words")]
    [InlineData("[INFO] [RCHEEVOS]: Identified game: 0 (3a67)", "", "", "")]
    [InlineData("[INFO] [RCHEEVOS]: Login failed: The access token has expired. Please log in again.", "out", "", "")]
    [InlineData("[INFO] [RCHEEVOS]: Unlocked unofficial achievement 5: x", "", "", "")]
    [InlineData("[INFO] [Core]: Loading dynamic libretro core", "", "", "")]
    public void TheEmulatorsLogIsUnderstood(string line, string what, string id, string name) => Assert.Equal((what, id, name), Unlocks.Heard(line));
    [Fact] public void ALogIsFollowedInWholeLines()
    {
        var f = Path.GetTempFileName(); try
        {
            File.WriteAllText(f, "one\r\ntw"); var t = new Unlocks.Tail(f, DateTime.Now.AddMinutes(-1)); Assert.Equal(["one"], t.More()); Assert.Empty(t.More()); File.AppendAllText(f, "o\nthree\n"); Assert.Equal(["two", "three"], t.More()); File.WriteAllText(f, "new\n"); Assert.Equal(["new"], t.More());
            File.SetLastWriteTime(f, DateTime.Now.AddDays(-1)); Assert.Empty(new Unlocks.Tail(f, DateTime.Now.AddMinutes(-1)).More());
        }
        finally { File.Delete(f); }
    }
    [Fact] public void RomsAreFoundByName()
    {
        var d = RetroAchievements.ByName(new() { ["3"] = "Legend of Zelda, The: Ocarina of Time", ["4"] = "~Hack~ Mario Kart 64", ["5"] = "Mario Kart 64", ["6"] = "Mario Kart 64 [Subset - Bonus]", ["7"] = "Pokemon Red Version | Pokemon Blue Version" });
        Assert.Equal("3", d[Titles.Key("The Legend of Zelda - Ocarina of Time")]); Assert.Equal("5", d[Titles.Key("Mario Kart 64")]); Assert.Equal("7", d[Titles.Key("Pokémon Blue Version")]); Assert.Equal(4, d.Count);
    }
    [Fact] public void ThePageOfAGameIsReadWithoutTheSitesNotes()
    {
        static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;
        var about = J("""{"Success":true,"GameId":5,"Title":"Kart","ImageIconUrl":"https://m/i.png","Sets":[{"Type":"core","Achievements":[{"ID":1,"Title":"A","Description":"a","Points":5,"Flags":3,"Rarity":60.5,"BadgeURL":"https://m/1.png","BadgeLockedURL":"https://m/1l.png"},{"ID":2,"Title":"B","Points":25,"Flags":3,"Rarity":4,"BadgeURL":"https://m/2.png","BadgeLockedURL":"https://m/2l.png"},{"ID":3,"Title":"Draft","Flags":5},{"ID":101000001,"Title":"Warning: Unknown Emulator","Flags":3}]},{"Type":"bonus","Achievements":[{"ID":9,"Title":"Extra","Flags":3}]}]}""");
        var when = new DateTime(2026, 12, 31); var s = RetroAchievements.Read("5", about, [J("""{"UserUnlocks":[]}"""), J("""{"UserUnlocks":[2]}""")], new() { ["2"] = when })!;
        Assert.Equal(("ra:5", "Kart", 2, 1), (s.Key, s.Name, s.Total, s.Got)); Assert.Equal(("B", when, "https://m/2.png", 25), (s.List[0].Name, s.List[0].At, s.List[0].Pic, s.List[0].Worth)); Assert.Equal("https://m/1l.png", s.List[1].Pic); Assert.Null(RetroAchievements.Read("5", J("{}"), [], []));
    }
    [Fact] public void EmulatorsAreSignedInAndOutAgain()
    {
        var d = Directory.CreateTempSubdirectory("uni"); try
        {
            var s = new Settings(); Assert.Empty(RetroAchievements.RetroArch(s, false, "x")); (s.RaUser, s.RaToken) = ("someone", "abc"); var l = RetroAchievements.RetroArch(s, true, @"C:\a\logs").ToDictionary(x => x.Item1, x => x.Item2);
            Assert.Equal(("true", "someone", "abc", "true", "false", "C:/a/logs"), (l["cheevos_enable"], l["cheevos_username"], l["cheevos_token"], l["cheevos_hardcore_mode_enable"], l["cheevos_visibility_unlock"], l["log_dir"])); s.TrophyPopups = false; Assert.Contains(("cheevos_visibility_unlock", "true"), RetroAchievements.RetroArch(s, false, "x"));
            var ini = new Ini(""); RetroAchievements.Pcsx2(s, false, ini, d.FullName); Assert.Equal(("true", "someone", "false"), (ini.Get("Achievements", "Enabled"), ini.Get("Achievements", "Username"), ini.Get("Achievements", "ChallengeMode"))); Assert.DoesNotContain("abc", ini.ToString()); Assert.Contains("Token = abc", File.ReadAllText(Path.Combine(d.FullName, "inis", "secrets.ini")));
            File.WriteAllText(Path.Combine(d.FullName, "inis", "PCSX2.ini"), ini.ToString()); File.WriteAllLines(Path.Combine(d.FullName, "retroarch.cfg"), ["cheevos_token = \"abc\"", "cheevos_enable = \"true\"", "video_vsync = \"true\""]); RetroAchievements.Forget(d.FullName);
            Assert.Equal(["video_vsync = \"true\""], File.ReadAllLines(Path.Combine(d.FullName, "retroarch.cfg"))); Assert.False(File.Exists(Path.Combine(d.FullName, "inis", "secrets.ini"))); Assert.DoesNotContain("someone", File.ReadAllText(Path.Combine(d.FullName, "inis", "PCSX2.ini")));
        }
        finally { d.Delete(true); }
    }
    [Fact] public void HardcoreHasNoGoingBack()
    {
        Assert.DoesNotContain(Backends.Commands("retroarch", true), c => c.Id == "load"); Assert.Contains(Backends.Commands("retroarch"), c => c.Id == "load");
        var s = new Settings { RaHardcore = true }; var b = new Backends(null!, s); Assert.False(b.Hardcore(null)); s.RaToken = "abc"; Assert.True(b.Hardcore(null)); Assert.False(b.Hardcore(3));
    }
    [Fact] public void TheTokenIsNotWrittenInPlainText() { var s = JsonSerializer.Serialize(new Settings { RaToken = "abcdefgh" }, Json.Opt); Assert.DoesNotContain("abcdefgh", s); Assert.Equal("abcdefgh", Json.Read<Settings>(s)!.RaToken); }
    [Fact] public void TheChimeIsAProperRecording() { var b = TrophyOverlay.Bells([600, 900], .5); Assert.Equal("RIFF", Encoding.ASCII.GetString(b, 0, 4)); Assert.Equal(b.Length - 8, BitConverter.ToInt32(b, 4)); Assert.Equal(b.Length - 44, BitConverter.ToInt32(b, 40)); Assert.Equal(0, BitConverter.ToInt16(b, b.Length - 2)); }
}
