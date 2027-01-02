using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Summa.Core;
using Summa.Library;

namespace Summa.Store;

/// <summary>One store's offer for a game.</summary>
internal sealed record Offer(string Shop, string Ref, string? Price, string? Was, int Off, bool Free, bool Owned, bool Pass = false);
/// <summary>A game somebody sells. The same game in two stores is one of these.</summary>
internal sealed class Sold
{
    public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string? About { get; set; } public string? Pic { get; set; } public string? Hero { get; set; } public string? Shot { get; set; }
    public bool Pad { get; set; } public bool Couch { get; set; } public string? By { get; set; } public string? Released { get; set; } public List<Offer> Offers { get; set; } = []; public string? Entry { get; set; } public long Size { get; set; }
    /// <summary>The store with the lowest price.</summary>
    public string? Best { get; set; }
}

/// <summary>
/// What the big stores sell: to look at, search and compare here. Buying always happens in the store itself, which Summa opens
/// at the right page. Steam, GOG and Microsoft publish their catalogs. Epic doesn't, and turns programs away from its shop, so that opens at a search for the game. The smaller sources are in Shops.Others.cs.
/// </summary>
internal sealed partial class Shops(LibraryService lib, Settings settings)
{
    static readonly string Country = Two(), Money = Coin();
    static string Two() { try { return RegionInfo.CurrentRegion.TwoLetterISORegionName is { Length: 2 } c && char.IsLetter(c[0]) ? c : "US"; } catch (ArgumentException) { return "US"; } }
    static string Coin() { try { return RegionInfo.CurrentRegion.ISOCurrencySymbol is "USD" or "EUR" or "GBP" or "AUD" or "CAD" or "PLN" or "CHF" or "SEK" or "NOK" or "DKK" or "BRL" or "CNY" ? RegionInfo.CurrentRegion.ISOCurrencySymbol : "USD"; } catch (ArgumentException) { return "USD"; } }
    readonly ConcurrentDictionary<string, Sold> seen = new(); readonly ConcurrentDictionary<string, (DateTime At, List<Sold> L)> kept = new();

    async Task<List<Sold>> Keep(string key, Func<Task<List<Sold>>> ask)
    {
        if (kept.TryGetValue(key, out var k) && DateTime.UtcNow - k.At < TimeSpan.FromHours(3)) return k.L;
        try { var l = await ask(); foreach (var s in l) seen[s.Id] = s; if (l.Count > 0) kept[key] = (DateTime.UtcNow, l); return l; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { Log.Warn($"shop {key}: {e.Message}"); return k.L ?? []; }
    }

    public async Task<object?> Front()
    {
        if (!settings.ArtOnline) return null; var none = Task.FromResult<List<Sold>>([]);
        var top = If("steam", () => Keep("top", () => Steam("filter=topsellers"))); var fresh = If("steam", () => Keep("new", () => Steam("filter=popularnew&sort_by=Released_DESC"))); var sale = If("steam", () => Keep("sale", () => Steam("specials=1&filter=topsellers"))); var couch = If("steam", () => Keep("couch", () => Steam("filter=topsellers&category3=24"))); var gog = If("gog", () => Keep("gog", () => Gog("order=desc:trending", 24)));
        var free = If("steam", () => Keep("free", async () => Free(await Steam("maxprice=free&filter=topsellers", 60)))); var share = If("steam", () => Keep("freecouch", async () => Free(await Steam("maxprice=free&category3=24", 60)))); var gift = If("epic", () => Keep("gift", Gifts)); var pass = If("xbox", () => Keep("pass", XboxInstalls.Popular)); var passNew = If("xbox", () => Keep("passnew", XboxInstalls.Recent)); var gogFree = If("gog", () => Keep("gogfree", async () => [.. Free(await Gog("order=desc:bestselling&price=between:0,0", 100)).Where(s => !Taster().IsMatch(s.Name)).Take(24)]));
        var itch = If("itch", () => Soon(Keep("itch", async () => [.. (await Itch("top-sellers")).Where(s => !s.Offers[0].Free)]))); var itchFree = If("itch", () => Soon(Keep("itchfree", () => Itch("free/top-rated")))); var legacy = If("legacy", () => Soon(Keep("legacy", () => Legacy("per_page=40&orderby=popularity&category=81,80,143,87,215"))));
        await Task.WhenAll(top, fresh, sale, couch, gog, free, share, gift, gogFree, pass, passNew, itch, itchFree, legacy); return new { itch = Mine(itch.Result), itchFree = Mine(itchFree.Result), legacy = Mine(legacy.Result), pass = Mine(pass.Result), passNew = Mine(passNew.Result), free = Mine(free.Result), freeCouch = Mine(share.Result), gifts = Mine(gift.Result), freeGog = Mine(gogFree.Result), top = Mine(top.Result), fresh = Mine(fresh.Result), sale = Mine(sale.Result), couch = Mine(couch.Result), gog = Mine(gog.Result) };
    }

    /// <summary>Stores list paid games among the free ones while they have a free weekend.</summary>
    static List<Sold> Free(List<Sold> l) => [.. l.Where(s => s.Offers.Any(o => o.Free))];
    [GeneratedRegex(@"\b(demo|prologue|playtest|soundtrack)\b", RegexOptions.IgnoreCase)] private static partial Regex Taster();

    public async Task<List<Sold>> Search(string q)
    {
        q = q.Trim(); if (q.Length < 2 || !settings.ArtOnline) return [];
        return Mine(await Keep("q:" + q.ToLowerInvariant(), async () =>
        {
            var steam = If("steam", () => Quiet(async () => { using var d = await Get($"https://store.steampowered.com/api/storesearch/?l=en&cc={Country}&term={Uri.EscapeDataString(q)}"); return await Items([.. d.RootElement.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt32())]); }));
            var gog = If("gog", () => Quiet(() => Gog("order=desc:score&query=like:" + Uri.EscapeDataString(q), 12))); var xbox = If("xbox", () => Quiet(() => XboxInstalls.Search(q))); var legacy = If("legacy", () => Soon(Quiet(() => Legacy("per_page=12&search=" + Uri.EscapeDataString(q))))); await Task.WhenAll(steam, gog, xbox, legacy);
            // itch's lists are already here. Its search isn't for programs.
            var itch = seen.Values.Where(s => s.Id.StartsWith("itch:") && About(s.Name, q)).Take(8).ToList(); List<Sold> Near(List<Sold> l) => [.. l.Where(g => About(g.Name, q))];
            return Join(Join(Join(Join(steam.Result, Near(gog.Result)), xbox.Result, "xbox"), itch, "itch"), Near(legacy.Result), "legacy");
        }));
    }
    /// <summary>One store being down shouldn't hide the other.</summary>
    static async Task<List<Sold>> Quiet(Func<Task<List<Sold>>> ask) { try { return await ask(); } catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { Log.Warn("shop: " + e.Message); return []; } }
    /// <summary>GOG answers with loosely related games when it doesn't have the one asked for.</summary>
    internal static bool About(string name, string q) { var n = Flat(name); return Flat(q).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(n.Contains); static string Flat(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N} ]", ""); }
    /// <summary>Puts GOG's offer next to Steam's when they sell the same game, by its exact name.</summary>
    internal static List<Sold> Join(List<Sold> a, List<Sold> b, string shop = "gog")
    {
        var l = a.ToList();
        foreach (var g in b) if (l.FirstOrDefault(x => Titles.Key(x.Name) == Titles.Key(g.Name)) is { } s) { if (s.Offers.All(o => o.Shop != shop)) s.Offers = [.. s.Offers, .. g.Offers]; if (s.Size == 0) s.Size = g.Size; } else l.Add(g);
        return l;
    }

    /// <summary>One game with every place on this PC that might sell it.</summary>
    public async Task<object> Details(string id)
    {
        var s = seen.GetValueOrDefault(id) ?? throw new IOException("That game isn't on the list anymore.");
        if ((await Search(s.Name)).FirstOrDefault(x => Titles.Key(x.Name) == Titles.Key(s.Name)) is { } hit) { s.Offers = [.. s.Offers.Concat(hit.Offers).DistinctBy(o => o.Shop)]; if (s.Size == 0) s.Size = hit.Size; }
        Mine([s]); var places = s.Offers.Select(o => new { o.Shop, o.Price, o.Was, o.Off, o.Free, o.Owned, here = Here(o.Shop), app = Clients.Exe(o.Shop) != null, search = false, o.Pass }).ToList();
        foreach (var shop in new[] { "epic", "xbox" }) if (On(shop) && Here(shop) && s.Offers.All(o => o.Shop != shop)) places.Add(new { Shop = shop, Price = (string?)null, Was = (string?)null, Off = 0, Free = false, Owned = OwnedIn(s, shop), here = true, app = true, search = true, Pass = false });
        return new { item = s, places = places.OrderByDescending(p => p.here).ThenBy(p => p.search).ToList() };
    }

    /// <summary>Which of these stores has an app on this PC that can open at a game. The apps of itch and Legacy Games can't.</summary>
    public static bool Here(string shop) => shop == "xbox" || shop is not ("itch" or "legacy") && Clients.Exe(shop) != null; // Windows brings the Microsoft Store along
    /// <summary>Where a store shows this game: its app's address when the app is here, and otherwise its website's.</summary>
    internal static string Address(string shop, string? at, string name, bool app) => (shop, app) switch
    {
        ("steam", true) => "steam://store/" + at, ("steam", _) => "https://store.steampowered.com/app/" + at,
        ("gog", true) => "goggalaxy://openStoreUrl/embed.gog.com/game/" + at, ("gog", _) => "https://www.gog.com/en/game/" + at,
        ("epic", true) when at != null => "com.epicgames.launcher://store/p/" + at, ("epic", false) when at != null => "https://store.epicgames.com/p/" + at,
        ("epic", true) => "com.epicgames.launcher://store/browse?q=" + Uri.EscapeDataString(Words(name)) + "&sortBy=relevancy&sortDir=DESC", ("epic", _) => "https://store.epicgames.com/browse?q=" + Uri.EscapeDataString(Words(name)) + "&sortBy=relevancy&sortDir=DESC",
        ("itch", _) when at != null && ItchPage().IsMatch(at) => at, ("legacy", _) when at != null => "https://legacygames.com/product/" + at + "/",
        ("xbox", _) when at != null => "ms-windows-store://pdp/?ProductId=" + at, ("xbox", _) => "ms-windows-store://search/?query=" + Uri.EscapeDataString(name), _ => throw new IOException("Summa doesn't know that store."),
    };
    /// <summary>A name with only its words left. Epic's app turns down an address with a colon or a trademark sign in it.</summary>
    static string Words(string name) => string.Join(' ', new string([.. name.Select(c => char.IsLetterOrDigit(c) || c is '\'' or '-' ? c : c is '™' or '®' or '©' ? '\0' : ' ')]).Replace("\0", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
    /// <summary>What Windows needs to know to install a game from Microsoft's store.</summary>
    public (string Product, string Name, bool Free) Xbox(string id) => seen.GetValueOrDefault(id) is { } s && s.Offers.FirstOrDefault(o => o.Shop == "xbox") is { } o ? (o.Ref, s.Name, o.Free) : throw new IOException("That game isn't on the list anymore.");
    /// <summary>Opens the store at the game. Gives back a web address when its app isn't here.</summary>
    public string? Open(string id, string shop)
    {
        var s = seen.GetValueOrDefault(id) ?? throw new IOException("That game isn't on the list anymore."); var at = s.Offers.FirstOrDefault(o => o.Shop == shop)?.Ref; if (shop is "steam" or "gog" or "itch" or "legacy" && at is null) throw new IOException("That store doesn't have this game.");
        var app = Here(shop); var to = Address(shop, at, s.Name, app); if (!app) return to;
        if (Paths.Testing) { Log.Info("test: " + to); return null; }
        // An Epic app that's already showing its store keeps the old page drawn over the new one. Its Unreal page takes the old one away.
        if (shop == "epic" && Around.ClientOpen("epic")) { Go("com.epicgames.launcher://ue"); _ = Task.Run(async () => { await Task.Delay(1200); try { Go(to); } catch (System.ComponentModel.Win32Exception e) { Log.Warn("epic: " + e.Message); } }); }
        else Go(to);
        return null;
    }
    static void Go(string to) => Process.Start(new ProcessStartInfo(to) { UseShellExecute = true })?.Dispose();

    /// <summary>Marks what the player already has. The library can change while a list is kept.</summary>
    List<Sold> Mine(List<Sold> l)
    {
        var steam = lib.All.Where(e => e.SteamAppId != null && e.Source == "steam").GroupBy(e => e.SteamAppId!).ToDictionary(g => g.Key, g => g.First().Id); var names = lib.All.Where(e => e.Kind == Kind.Game && !e.Hidden).GroupBy(e => Titles.Key(e.Name)).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var s in l)
        {
            var same = names.GetValueOrDefault(Titles.Key(s.Name)) ?? []; s.Offers = [.. s.Offers.Select(o => o with { Owned = o.Shop == "steam" ? steam.ContainsKey(o.Ref) : same.Any(e => e.Source == o.Shop) })]; s.Best = Cheapest(s.Offers);
            s.Entry = s.Offers.Where(o => o.Shop == "steam").Select(o => steam.GetValueOrDefault(o.Ref)).FirstOrDefault(x => x != null) ?? same.OrderByDescending(e => e.Installed).FirstOrDefault()?.Id;
        }
        return l;
    }
    bool OwnedIn(Sold s, string shop) => lib.All.Any(e => e.Kind == Kind.Game && e.Source == shop && Titles.Key(e.Name) == Titles.Key(s.Name));

    static async Task<JsonDocument> Get(string url) { using var r = await Net.Http.GetAsync(url); r.EnsureSuccessStatusCode(); return JsonDocument.Parse(await r.Content.ReadAsStringAsync()); }

    // ---------- Steam ----------
    [GeneratedRegex(@"data-ds-appid=""(\d+)""")] private static partial Regex App();
    [GeneratedRegex(@"data-ds-descids=""\[([\d,]*)\]""")] private static partial Regex Descriptors();
    /// <summary>The games on a page of Steam's search, in order. Only ones a controller can play, and nothing marked for adults only.</summary>
    internal static List<int> Listed(string html) => [.. html.Split("<a href=").Where(a => App().IsMatch(a) && !Descriptors().Match(a).Groups[1].Value.Split(',').Any(d => d is "3" or "4")).Select(a => int.Parse(App().Match(a).Groups[1].Value)).Distinct()];
    static async Task<List<Sold>> Steam(string what, int many = 30) { using var d = await Get($"https://store.steampowered.com/search/results/?query&start=0&count={many}&category1=998&category2=28&infinite=1&l=en&cc={Country}&{what}"); return await Items(Listed(d.RootElement.GetProperty("results_html").GetString() ?? "")); }
    static async Task<List<Sold>> Items(List<int> ids)
    {
        if (ids.Count == 0) return [];
        var ask = JsonSerializer.Serialize(new { ids = ids.Select(i => new { appid = i }), context = new { language = "english", country_code = Country }, data_request = new { include_assets = true, include_release = true, include_basic_info = true, include_platforms = true } });
        using var d = await Get("https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(ask));
        var by = d.RootElement.GetProperty("response").GetProperty("store_items").EnumerateArray().Select(ReadSteam).OfType<Sold>().DistinctBy(s => s.Id).ToDictionary(s => s.Id); return [.. ids.Select(i => by.GetValueOrDefault("steam:" + i)).OfType<Sold>()];
    }
    static string? S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static int N(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
    static JsonElement P(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;
    static bool Has(JsonElement e, string k, params int[] any) => P(e, k) is { ValueKind: JsonValueKind.Array } a && a.EnumerateArray().Any(x => any.Contains(x.GetInt32()));
    internal static Sold? ReadSteam(JsonElement x)
    {
        // Type 0 is a game. The rest are hardware, soundtracks, add-ons and videos.
        if (Has(x, "content_descriptorids", 3, 4)) return null; // adults only
        if (N(x, "success") != 1 || N(x, "type") != 0 || S(x, "name") is not { } name || P(P(x, "platforms"), "windows").ValueKind != JsonValueKind.True) return null;
        var id = N(x, "appid"); var a = P(x, "assets"); var form = S(a, "asset_url_format"); string? Pic(params string[] keys) => form is null ? null : keys.Select(k => S(a, k)).FirstOrDefault(f => f != null) is { } f ? "https://shared.akamai.steamstatic.com/store_item_assets/" + form.Replace("${FILENAME}", f) : null;
        var buy = P(x, "best_purchase_option"); var free = P(x, "is_free").ValueKind == JsonValueKind.True; var off = N(buy, "discount_pct"); var info = P(x, "basic_info"); var cats = P(x, "categories"); var at = P(x, "release");
        return new Sold
        {
            Id = "steam:" + id, Name = name, About = System.Net.WebUtility.HtmlDecode(S(info, "short_description")), Pic = Pic("main_capsule", "header"), Hero = Pic("library_hero", "raw_page_background"), Pad = Has(cats, "controller_categoryids", 28), Couch = Has(cats, "supported_player_categoryids", 24, 37, 39),
            By = P(info, "developers") is { ValueKind: JsonValueKind.Array } devs ? devs.EnumerateArray().Select(d => S(d, "name")).FirstOrDefault() : null, Released = N(at, "steam_release_date") is > 0 and var t ? DateTimeOffset.FromUnixTimeSeconds(t).ToString("yyyy-MM-dd") : null,
            Offers = [new("steam", id.ToString(), S(buy, "formatted_final_price"), off > 0 ? S(buy, "formatted_original_price") : null, off, free, false)],
        };
    }

    // ---------- Epic ----------
    /// <summary>What Epic gives away this week. It's the only list Epic publishes.</summary>
    static async Task<List<Sold>> Gifts() { using var d = await Get($"https://store-site-backend-static-ipv4.ak.epicgames.com/freeGamesPromotions?locale=en-US&country={Country}&allowCountries={Country}"); return [.. d.RootElement.GetProperty("data").GetProperty("Catalog").GetProperty("searchStore").GetProperty("elements").EnumerateArray().Select(e => ReadEpic(e, DateTime.UtcNow)).OfType<Sold>()]; }
    internal static Sold? ReadEpic(JsonElement x, DateTime now)
    {
        static IEnumerable<JsonElement> L(JsonElement e, string k) => P(e, k) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];
        if (S(x, "title") is not { } name || N(P(P(x, "price"), "totalPrice"), "discountPrice") != 0) return null;
        // The list also has next week's games, and ones that are only cheaper. An offer that leaves 0% of the price is a gift.
        if (!L(P(x, "promotions"), "promotionalOffers").SelectMany(o => L(o, "promotionalOffers")).Any(o => P(P(o, "discountSetting"), "discountPercentage") is { ValueKind: JsonValueKind.Number } n && n.GetInt32() == 0 && DateTimeOffset.TryParse(S(o, "startDate"), out var from) && from <= now && DateTimeOffset.TryParse(S(o, "endDate"), out var to) && to > now)) return null;
        var slug = L(x, "offerMappings").Concat(L(P(x, "catalogNs"), "mappings")).Select(m => S(m, "pageSlug")).Append(S(x, "productSlug")?.Split('/')[0]).FirstOrDefault(s => s != null && Regex.IsMatch(s, "^[a-z0-9-]+$")); if (slug is null) return null;
        string? Pic(params string[] types) => types.Select(t => L(x, "keyImages").FirstOrDefault(i => S(i, "type") == t)).Select(i => S(i, "url")).FirstOrDefault(u => u?.StartsWith("https://") == true); var wide = Pic("OfferImageWide", "DieselStoreFrontWide", "featuredMedia", "Thumbnail"); var about = S(x, "description");
        return new Sold { Id = "epic:" + slug, Name = name, About = about == name ? null : about, Pic = wide, Hero = wide, By = S(P(x, "seller"), "name") is { } by && !by.Contains("Epic Dev") ? by : null, Offers = [new("epic", slug, null, null, 0, true, false)] };
    }

    // ---------- GOG ----------
    static async Task<List<Sold>> Gog(string what, int many) { using var d = await Get($"https://catalog.gog.com/v1/catalog?limit={many}&productType=in:game,pack&countryCode={Country}&currencyCode={Money}&locale=en-US&{what}"); return [.. d.RootElement.GetProperty("products").EnumerateArray().Select(ReadGog).OfType<Sold>()]; }
    internal static Sold? ReadGog(JsonElement x)
    {
        if (S(x, "title") is not { } name || S(x, "slug") is not { } slug) return null; var p = P(x, "price"); var off = int.TryParse(S(p, "discount")?.Trim('-', '%'), out var o) ? o : 0;
        string? First(string k) => P(x, k) is { ValueKind: JsonValueKind.Array } l ? l.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()).FirstOrDefault() : null;
        bool Can(params string[] any) => P(x, "features") is { ValueKind: JsonValueKind.Array } l && l.EnumerateArray().Any(f => any.Contains(S(f, "slug")));
        var free = S(P(p, "finalMoney"), "amount") is "0.00" or "0"; var shot = First("screenshots")?.Replace("{formatter}", "1600");
        return new Sold { Id = "gog:" + slug, Name = name, Pic = S(x, "coverHorizontal"), Hero = S(x, "galaxyBackgroundImage") ?? shot, Shot = shot, By = First("developers"), Released = S(x, "releaseDate")?.Replace('.', '-'), Pad = Can("controller_support"), Couch = false, Offers = [new("gog", slug, S(p, "final"), off > 0 ? S(p, "base") : null, off, free, false)] };
    }
}
