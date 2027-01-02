using System.IO;
using System.Text.Json;
using Summa.Store;
using Xunit;

namespace Summa.Tests;

public sealed class DirectTests
{
    static JsonElement J(string s) => JsonDocument.Parse(s.Replace('\'', '"')).RootElement;
    static string Temp(params string[] files) { var d = Path.Combine(Path.GetTempPath(), "direct-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); foreach (var f in files) { var p = Path.Combine(d, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, ""); } return d; }

    [Theory]
    [InlineData("[DLManager] INFO: = Progress: 25.00% (10/40), Running for 00:00:05, ETA: 00:00:15", 1000, 250, 1000)]
    [InlineData("[PROGRESS] INFO: = Progress: 12.34 1234/10000, Running for: 00:00:05, ETA: 00:00:15", 5, 1234, 10000)]
    [InlineData("[PROGRESS] INFO: = Progress: 100.0 10001/10000, Running for: 00:00:05", 5, 10000, 10000)]
    public void EveryHelpersProgressIsRead(string line, long size, long done, long total) => Assert.Equal((done, total), Direct.Progress(line, size));
    [Fact] public void OtherLinesAreNotProgress() => Assert.Null(Direct.Progress("[DLManager] INFO:  + Download\t- 10.00 MiB/s (raw)", 1000));

    [Theory]
    [InlineData(" ! Failure: Not enough available disk space!", "free space")]
    [InlineData("[MAIN] ERROR: Not enough disk space", "free space")]
    [InlineData("[cli] ERROR: Login failed! Cannot continue.", "sign in again")]
    [InlineData("[cli] ERROR: something else", "didn't deliver")]
    [InlineData("ValueError: No saved credentials", "sign in again")]
    public void TroubleIsPutInWords(string line, string says) { Assert.True(Direct.Bad(line)); Assert.Contains(says, Direct.Said(new(1, "", [line]))); }

    [Fact] public void TheAnswerIsFoundBetweenOtherLines() => Assert.Equal(3, Direct.Json1("hello\n{\"a\":3}\r\nbye\n")!.Value.GetProperty("a").GetInt32());

    [Fact] public void EpicLeavesOutAddOnsAndOtherStoresGames()
    {
        var l = Direct.Epic(JsonDocument.Parse("""
        [{"app_name":"A","app_title":"Good","asset_infos":{"Windows":"GameAsset(app_name='A', build_version='1.2 b', catalog_item_id='')"},"metadata":{"namespace":"n","id":"i","keyImages":[{"type":"DieselGameBoxTall","url":"https://x/y.jpg"}],"categories":[{"path":"games"}]}},
         {"app_name":"B","app_title":"Add-on","metadata":{"mainGameItem":{"id":"i"}}},
         {"app_name":"C","app_title":"Ubisoft one","metadata":{"customAttributes":{"ThirdPartyManagedProvider":{"value":"Uplay"}}}},
         {"app_name":"D","app_title":"Engine","metadata":{"categories":[{"path":"engines"}]}}]
        """).RootElement);
        var g = Assert.Single(l); Assert.Equal(("A", "1.2 b", "n%3Ai%3AA", "https://x/y.jpg"), (g.App, g.Version, g.Link, g.Cover));
    }
    [Fact] public void AmazonAndGogListsAreRead()
    {
        Assert.Equal("T", Assert.Single(Direct.Amazon(J("[{'id':'e','product':{'id':'p','title':'T'}},{'id':'f','product':{'id':'q'}}]"))).Name);
        Assert.Equal("7", Assert.Single(Direct.GogPage(J("{'products':[{'id':7,'title':'T','isGame':true,'worksOn':{'Windows':true}},{'id':8,'title':'Mac','worksOn':{'Windows':false}},{'id':9,'title':'Film','isGame':false}]}"))).App);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("", "\"\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData(@"C:\my games\", "\"C:\\my games\\\\\"")]
    public void WordsAreQuotedAsWindowsExpects(string word, string line) => Assert.Equal(line, Direct.Join([word]));

    [Theory] [InlineData("Ori: The Collection™", "Ori The Collection")] [InlineData("CON", "Game CON")] [InlineData("...", "Game ")] [InlineData("100% Orange?", "100 Orange")]
    public void FoldersGetNamesWindowsTakes(string name, string folder) => Assert.Equal(folder.Trim(), Direct.Plain(name).Trim());

    [Fact] public void OnlyAGamesOwnFolderIsRemoved()
    {
        Assert.True(Direct.Mine(@"D:\Summa Games\Portal")); Assert.True(Direct.Mine(@"D:\Portal")); Assert.False(Direct.Mine(@"D:\")); Assert.False(Direct.Mine("Portal"));
        foreach (var f in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.ProgramFiles }) Assert.False(Direct.Mine(Environment.GetFolderPath(f)));
        Assert.False(Direct.Mine(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))!));
    }
    [Fact] public void PathsFromAGameStayInItsFolder() { Assert.Equal(@"D:\G\bin\a.exe", Direct.Inside(@"D:\G", "bin/a.exe")); Assert.Null(Direct.Inside(@"D:\G", @"..\..\Windows\a.exe")); Assert.Null(Direct.Inside(@"D:\G", @"C:\Windows\a.exe")); }

    [Fact] public void EpicAndAmazonSayHowToStart()
    {
        var d = @"D:\G"; var p = Direct.Read("epic", """{"game_parameters":["-a"],"user_parameters":[],"egl_parameters":["-epicusername=A B"],"game_executable":"bin/g.exe","working_directory":"D:\\G\\bin","environment":{"X":"1"}}""", d)!;
        Assert.Equal((@"D:\G\bin\g.exe", "-a \"-epicusername=A B\"", @"D:\G\bin", "1"), (p.Exe, p.Args, p.Cwd, p.Env["X"]));
        var a = Direct.Read("amazon", """{"command":{"instruction":"D:\\G\\g.exe","arguments":["-z"]},"env":{"FUEL_DIR":"y"}}""", d)!; Assert.Equal((@"D:\G\g.exe", "-z", d, "y"), (a.Exe, a.Args, a.Cwd, a.Env["FUEL_DIR"]));
        Assert.Null(Direct.Read("epic", """{"game_executable":"C:\\Windows\\System32\\cmd.exe"}""", d)); Assert.Null(Direct.Read("epic", "no answer", d));
    }
    [Fact] public void GogStartsItsFirstTask()
    {
        var s = Direct.GogStart(J("{'playTasks':[{'type':'URLTask','link':'x'},{'type':'FileTask','path':'setup.exe'},{'type':'FileTask','isPrimary':true,'path':'bin\\\\g.exe','arguments':'-x','workingDir':'bin'}]}"), @"D:\G");
        Assert.Equal((@"D:\G\bin\g.exe", "-x", @"D:\G\bin"), s); Assert.Null(Direct.GogStart(J("{'playTasks':[]}"), @"D:\G"));
    }
    [Fact] public void GogSizesAddTheLanguageAndAddOns() => Assert.Equal((115, 230), Direct.GogSize(J("{'size':{'*':{'download_size':100,'disk_size':200},'de-DE':{'download_size':10,'disk_size':20},'en-US':{'download_size':99,'disk_size':99}},'dlcs':[{'size':{'*':{'download_size':5,'disk_size':10}}}]}"), "de-DE"));

    [Fact] public void GogRunsSettingsThenRuntimes()
    {
        var run = Temp(@"__redist\MSVC2017\vc.exe", @"__redist\PHYSX\p.msi", @"__redist\ISI\scriptinterpreter.exe"); var sup = Temp(@"1\1\set.exe"); var g = new Direct.Got { Store = "gog", App = "1", Dir = @"D:\G", Version = "55" };
        var redist = J("{'depots':[{'dependencyId':'MSVC2017','executable':{'path':'__redist/MSVC2017/vc.exe','arguments':'/q'}},{'dependencyId':'PHYSX','executable':{'path':'__redist/PHYSX/p.msi'}},{'dependencyId':'OTHER','executable':{'path':'__redist/MSVC2017/vc.exe'}},{'dependencyId':'ISI','executable':{'path':''}}]}");
        try
        {
            var m = J("{'version':2,'scriptInterpreter':true,'dependencies':['MSVC2017','PHYSX'],'products':[{'productId':'1'},{'productId':'2'}]}"); Assert.Equal(["MSVC2017", "PHYSX", "ISI"], Direct.GogNeeds(m)); var l = Direct.GogSteps(m, redist, g, "1.0", run, sup, "de");
            Assert.Equal(3, l.Count); Assert.Null(l[0].Key); Assert.Contains("\"/DIR=D:\\G\" /Language=German", l[0].Args); Assert.Contains("/ProductId=1 ", l[0].Args); Assert.Equal(("gog:MSVC2017", "/q"), (l[1].Key, l[1].Args)); Assert.Equal("msiexec", l[2].Exe);
            var own = Direct.GogSteps(J("{'version':2,'products':[{'productId':'1','temp_executable':'1/set.exe'}]}"), default, g, "", "", Path.Combine(sup, "1"), "xx"); Assert.Empty(own);
            own = Direct.GogSteps(J("{'version':2,'products':[{'productId':'1','temp_executable':'set.exe'}]}"), default, g, "", "", Path.Combine(sup, "1"), "xx"); Assert.EndsWith(@"1\1\set.exe", Assert.Single(own).Exe);
        }
        finally { Directory.Delete(run, true); Directory.Delete(sup, true); }
    }

    [Theory] [InlineData("https://embed.gog.com/on_login_success?origin=client&code=abc_DEF-12345", "abc_DEF-12345")] [InlineData("https://embed.gog.com/on_login_success?code=a%20b%22cdefgh", null)] [InlineData("https://embed.gog.com/on_login_success", null)]
    public void OnlyAWellFormedCodeIsTaken(string at, string? code) => Assert.Equal(code, Direct.Query(new Uri(at), "code"));
    [Fact] public void HelpersAreOneExactFileFromTheirProjects() => Assert.All(Direct.Helpers, h => { Assert.StartsWith("https://github.com/", h.Url); Assert.Matches("^[0-9a-f]{64}$", h.Sha); Assert.Contains(h.Version, h.Url); });
}

/// <summary>Steam, Amazon's phone sign-in and Microsoft's catalog.</summary>
public sealed class StoreLinkTests
{
    static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;
    static string Key(string inside) => "h." + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(inside)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".s";

    [Fact] public void SteamsKeySaysWhoseItIsAndHowLongItLasts()
    {
        var k = Key("""{"sub":"76561190000000001","exp":1900000000}"""); Assert.Equal("76561190000000001", SteamLink.Who(k)); Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1900000000).UtcDateTime, SteamLink.Until(k));
        Assert.Null(SteamLink.Who("nonsense")); Assert.Null(SteamLink.Who(Key("""{"sub":"me"}"""))); Assert.Equal(k, SteamLink.Key("steamLoginSecure=7656%7C%7C" + k + "; Path=/; Secure")); Assert.Null(SteamLink.Key("sessionid=abc"));
    }
    [Fact] public void ThisPcIsFoundAmongTheAccountsOthers()
    {
        var l = J("""{"sessions":[{"client_instanceid":"11","machine_name":"DECK"},{"client_instanceid":"0","machine_name":"DESK"},{"client_instanceid":"22","machine_name":"desk"}]}"""); Assert.Equal("22", SteamLink.Session(l, "DESK")); Assert.Null(SteamLink.Session(l, "OTHER")); Assert.Null(SteamLink.Session(J("{}"), "DESK"));
    }
    [Fact] public void AmazonsSignInIsLockedTheWayNileReadsIt()
    {
        var key = System.Security.Cryptography.SHA256.HashData("id"u8); var b = Direct.Lock("hello there, this is longer than a block"u8.ToArray(), key); using var a = System.Security.Cryptography.Aes.Create(); a.Key = key;
        Assert.Equal("hello there, this is longer than a block"u8.ToArray(), a.DecryptCbc(b.AsSpan(16), a.DecryptEcb(b.AsSpan(0, 16), System.Security.Cryptography.PaddingMode.None)));
    }
    static string Product(string platform, string prices, string kind = "Game") => """
        {"ProductId":"9ABCDEFGHIJK","ProductKind":"KIND","LocalizedProperties":[{"ProductTitle":"Some Game","DeveloperName":"","PublisherName":"Them","ShortDescription":"About it","Images":[{"ImagePurpose":"Screenshot","Uri":"//x/s"},{"ImagePurpose":"TitledHeroArt","Uri":"//x/t"}]}],
         "MarketProperties":[{"OriginalReleaseDate":"2024-05-06T00:00:00Z"}],"Properties":{"Attributes":[{"Name":"SharedSplitScreen"}]},
         "DisplaySkuAvailabilities":[{"Sku":{"SkuType":"full","Properties":{"Packages":[{"MaxDownloadSizeInBytes":500,"PlatformDependencies":[{"PlatformName":"PLATFORM"}]}]}},"Availabilities":[PRICES]}]}
        """.Replace("KIND", kind).Replace("PLATFORM", platform).Replace("PRICES", prices);
    static string Price(int now, int was, string also = "") => "{\"Actions\":[\"Purchase\"" + also + "],\"OrderManagementData\":{\"Price\":{\"ListPrice\":" + now + ",\"MSRP\":" + was + ",\"CurrencyCode\":\"XTS\"}}}";
    [Fact] public void MicrosoftsGamesAreRead()
    {
        var s = XboxInstalls.Read(J(Product("Windows.Desktop", Price(1, 20) + "," + Price(5, 20, ",\"Browse\""))), ["9ABCDEFGHIJK"])!; var o = s.Offers[0];
        Assert.Equal(("xbox:9ABCDEFGHIJK", "Some Game", "Them", "2024-05-06", true, 500L), (s.Id, s.Name, s.By, s.Released, s.Couch, s.Size)); Assert.Equal(("https://x/t?w=640", 75, false, true), (s.Pic, o.Off, o.Free, o.Pass)); Assert.NotNull(o.Was);
        Assert.True(XboxInstalls.Read(J(Product("Windows.Universal", Price(0, 0))), [])!.Offers[0].Free); var only = XboxInstalls.Read(J(Product("Windows.Desktop", "")), [])!.Offers[0]; Assert.False(only.Free); Assert.Null(only.Price);
        Assert.Null(XboxInstalls.Read(J(Product("Windows.Xbox", Price(5, 5))), [])); Assert.Null(XboxInstalls.Read(J(Product("Windows.Desktop", Price(5, 5), "Application")), []));
    }
    [Theory] [InlineData("9ABCDEFGHIJK", true)] [InlineData("9ABC&x=1DEFG", false)] [InlineData("", false)] public void OnlyRealProductNumbersAreUsed(string id, bool good) => Assert.Equal(good, XboxInstalls.Good(id));
}
