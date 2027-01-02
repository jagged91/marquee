using System.IO;
using System.Text.Json;
using Summa.Store;
using Xunit;

namespace Summa.Tests;

public class StoreListTests
{
    static string Data(string f) { var d = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(d, "data", f))) d = Path.GetDirectoryName(d.TrimEnd('\\'))!; return File.ReadAllText(Path.Combine(d, "data", f)); }
    static readonly string Brew = """{"id":"hb-x","repo":"homebrew:x","name":"X","kind":"homebrew","about":"A game.","systems":["nintendo_nes"],"url":"https://raw.githubusercontent.com/a/b/c/x.nes","size":100,"blob":"0123456789012345678901234567890123456789"}""";
    static int Kept(string item) => StoreList.Read($$"""{"format":1,"version":5,"items":[{{item}}]}""")!.Items.Count;

    [Fact]
    public void Everything_in_the_shipped_list_is_accepted_and_plays_on_a_known_console()
    {
        var raw = Data("store.json"); using var d = JsonDocument.Parse(raw); var l = StoreList.Read(raw)!; Assert.Equal(d.RootElement.GetProperty("items").GetArrayLength(), l.Items.Count);
        var systems = Data("systems.json"); Assert.All(l.Items.Where(i => i.Kind == StoreList.Homebrew), i => { Assert.Contains($"\"{i.Systems![0]}\"", systems); Assert.False(string.IsNullOrEmpty(i.License)); });
    }
    [Fact] public void Homebrew_with_everything_it_needs_is_accepted() => Assert.Equal(1, Kept(Brew));
    [Theory]
    [InlineData("https://raw", "http://raw")] [InlineData("raw.githubusercontent.com", "example.com")] [InlineData("\"size\":100", "\"size\":0")] [InlineData("nintendo_nes", "nintendo_switch")] [InlineData("homebrew:x", "homebrew:../x")] [InlineData("\"blob\":\"0", "\"blob\":\"")]
    public void Homebrew_that_cannot_be_checked_is_left_out(string from, string to) => Assert.Equal(0, Kept(Brew.Replace(from, to)));
    [Fact]
    public void Lists_this_version_does_not_understand_are_ignored() { Assert.Null(StoreList.Read("""{"format":2,"version":9,"items":[]}""")); Assert.Null(StoreList.Read("<html>")); Assert.Equal(0, Kept("""{"id":"y","repo":"ryujinx/ryujinx","name":"Y","kind":"app","about":""}""")); }
    [Fact] public void Checksum_is_the_one_git_uses() => Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", StoreService.GitHash("hello\n"u8.ToArray()));
}

public class ShopTests
{
    [Fact]
    public void Adult_games_are_left_off_steams_list() => Assert.Equal([10, 30], Shops.Listed("""x<a href="a" data-ds-appid="10" data-ds-descids="[1,2,5]"><a href="b" data-ds-appid="20" data-ds-descids="[3]"><a href="c" data-ds-appid="30"><a href="c" data-ds-appid="30">"""));
    [Fact]
    public void Reads_steam_and_puts_gog_next_to_it()
    {
        using var s = JsonDocument.Parse("""{"success":1,"type":0,"appid":7,"name":"Some Game™","platforms":{"windows":true},"categories":{"controller_categoryids":[28],"supported_player_categoryids":[24]},"assets":{"asset_url_format":"steam/apps/7/${FILENAME}?t=1","header":"h.jpg"},"best_purchase_option":{"formatted_final_price":"$5.00","formatted_original_price":"$10.00","discount_pct":50}}""");
        using var g = JsonDocument.Parse("""{"title":"Some Game","slug":"some_game","price":{"final":"$4.00","base":"$4.00","discount":null,"finalMoney":{"amount":"4.00"}}}""");
        var a = Shops.ReadSteam(s.RootElement)!; Assert.True(a.Pad && a.Couch); Assert.EndsWith("steam/apps/7/h.jpg?t=1", a.Pic); Assert.Equal(("$5.00", "$10.00", 50), (a.Offers[0].Price, a.Offers[0].Was, a.Offers[0].Off));
        var one = Assert.Single(Shops.Join([a], [Shops.ReadGog(g.RootElement)!])); Assert.Equal(["steam", "gog"], one.Offers.Select(o => o.Shop));
    }
    [Theory] [InlineData("Baldur's Gate 3", "baldurs gate", true)] [InlineData("Blood Bowl: Chaos Edition", "hades", false)]
    public void Loose_matches_are_left_out(string name, string q, bool want) => Assert.Equal(want, Shops.About(name, q));
    [Fact]
    public void Hardware_and_soundtracks_are_not_games() { using var s = JsonDocument.Parse("""{"success":1,"type":10,"appid":7,"name":"A Box","platforms":{"windows":true}}"""); Assert.Null(Shops.ReadSteam(s.RootElement)); }
    static string Gift(string slug, int left, string from, string to) => $$$"""{"title":"Some Game","description":"Run.","keyImages":[{"type":"OfferImageWide","url":"https://cdn1.epicgames.com/w.jpg"}],"productSlug":"{{{slug}}}","catalogNs":{"mappings":null},"price":{"totalPrice":{"discountPrice":0,"originalPrice":1999}},"promotions":{"promotionalOffers":[{"promotionalOffers":[{"startDate":"{{{from}}}","endDate":"{{{to}}}","discountSetting":{"discountPercentage":{{{left}}}}}]}]}}""";
    [Theory]
    [InlineData("some-game/home", 0, "2026-12-31T16:00:00.000Z", "2027-01-07T16:00:00.000Z", "epic:some-game")]
    [InlineData("some-game", 0, "2027-01-07T16:00:00.000Z", "2027-01-14T16:00:00.000Z", null)]
    [InlineData("some-game", 50, "2026-12-31T16:00:00.000Z", "2027-01-07T16:00:00.000Z", null)]
    [InlineData("[]", 0, "2026-12-31T16:00:00.000Z", "2027-01-07T16:00:00.000Z", null)]
    public void Only_what_epic_gives_away_right_now_is_listed(string slug, int left, string from, string to, string? want)
    {
        using var d = JsonDocument.Parse(Gift(slug, left, from, to)); var s = Shops.ReadEpic(d.RootElement, new(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc)); Assert.Equal(want, s?.Id); if (s != null) { Assert.True(s.Offers[0].Free); Assert.EndsWith("w.jpg", s.Pic); }
    }
    [Theory]
    [InlineData("steam", "7", true, "steam://store/7")] [InlineData("epic", "a-b", true, "com.epicgames.launcher://store/p/a-b")] [InlineData("epic", "a-b", false, "https://store.epicgames.com/p/a-b")] [InlineData("steam", "7", false, "https://store.steampowered.com/app/7")] [InlineData("xbox", null, true, "ms-windows-store://search/?query=A%26B%20C")]
    public void Opens_the_right_page(string shop, string? at, bool app, string want) => Assert.Equal(want, Shops.Address(shop, at, "A&B C", app));
    static string Itch(string name, string link, string price, string about, string more = "") => $"<item><title>{name} [Windows]</title><plainTitle>{name}</plainTitle><imageurl>https://img.itch.zone/a.png</imageurl><price>{price}</price>{more}<link>{link}</link><description><![CDATA[{about}<img src=\"x\"/>]]></description><pubDate>Tue, 08 Aug 2023 03:40:15 GMT</pubDate></item>";
    [Fact]
    public void Reads_itchs_list_without_adult_games_and_demos()
    {
        var l = Shops.ReadItch("<rss><channel>" + Itch("Tom&#039;s Game", "https://tom.itch.io/game", "$7.49", "Dig.", "<discountpercent>50</discountpercent><fullPrice>$14.99</fullPrice>") + Itch("Free One", "https://a.itch.io/b", "$0.00", "Fun") + Itch("Night", "https://a.itch.io/c", "$1.00", "18+ story") + Itch("Dig [DEMO]", "https://a.itch.io/d", "$0.00", "") + Itch("Elsewhere", "https://itch.io.bad.com/e", "$1.00", "") + "</channel></rss>");
        Assert.Equal(["itch:tom/game", "itch:a/b"], l.Select(s => s.Id)); Assert.Equal("Tom's Game", l[0].Name); Assert.Equal("Dig.", l[0].About); Assert.Equal(new Offer("itch", "https://tom.itch.io/game", "$7.49", "$14.99", 50, false, false), l[0].Offers[0]); Assert.True(l[1].Offers[0].Free);
        Assert.Throws<InvalidOperationException>(() => Shops.ReadItch("<html><br>"));
    }
    [Theory] [InlineData("Single Games", "1699", "legacy:a-pack")] [InlineData("5 Game Packs", "1699", "legacy:a-pack")] [InlineData("Giveaway", "0", null)] [InlineData("Membership", "499", null)] [InlineData("Single Games", "0", null)]
    public void Only_games_from_legacys_shop(string kind, string price, string? want)
    {
        using var d = JsonDocument.Parse($$"""{"name":"A &#8211; Pack","slug":"a-pack","short_description":"<p>Includes: A</p>","prices":{"price":"{{price}}","regular_price":"3398","currency_symbol":"$","currency_minor_unit":2},"images":[{"src":"https://legacygames.com/a.webp"}],"categories":[{"name":"{{kind}}"}]}""");
        var s = Shops.ReadLegacy(d.RootElement); Assert.Equal(want, s?.Id); if (s != null) { Assert.Equal("A \u2013 Pack", s.Name); Assert.Equal(new Offer("legacy", "a-pack", "$16.99", "$33.98", 50, false, false), s.Offers[0]); }
    }
    [Theory] [InlineData("$59.99", "$11.99", "epic")] [InlineData("1.299,99 \u20ac", "999,00 \u20ac", "epic")] [InlineData("$5", "$11.99", "steam")] [InlineData("59,99z\u0142", "$11.99", "steam")] [InlineData(null, "$3.00", "epic")]
    public void The_lowest_price_goes_first_unless_currencies_differ(string? steam, string epic, string want) => Assert.Equal(want, Shops.Cheapest([new("steam", "1", steam, null, 0, false, false), new("epic", "a", epic, null, 0, false, false)]));
    [Theory] [InlineData("itch", "https://tom.itch.io/game", "https://tom.itch.io/game")] [InlineData("legacy", "a-pack", "https://legacygames.com/product/a-pack/")]
    public void Small_stores_open_on_the_web(string shop, string at, string want) { Assert.Equal(want, Shops.Address(shop, at, "A", false)); Assert.False(Shops.Here(shop)); }
}
