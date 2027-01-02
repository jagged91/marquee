using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Summa.Core;
using Summa.Library;

namespace Summa.Store;

/// <summary>
/// The smaller sources for the store. Any of them can go missing without the rest noticing. itch has feeds of its lists, and asks programs to leave its search alone. Legacy Games has an open shop.
/// </summary>
internal sealed partial class Shops
{
    /// <summary>The stores whose games can be listed. The player picks which in Settings, and the others aren't asked anything.</summary>
    internal static readonly string[] Listable = ["steam", "epic", "gog", "xbox", "itch", "legacy"];
    bool On(string shop) => !settings.ShopsOff.Contains(shop);
    Task<List<Sold>> If(string shop, Func<Task<List<Sold>>> ask) => On(shop) ? ask() : Task.FromResult<List<Sold>>([]);
    /// <summary>The player changed which stores are listed.</summary>
    public void Forget() { kept.Clear(); seen.Clear(); }

    /// <summary>A slow store shouldn't hold up the others. What it says later is there the next time the page opens.</summary>
    static async Task<List<Sold>> Soon(Task<List<Sold>> t) => await Task.WhenAny(t, Task.Delay(6000)) == t ? await t : [];

    /// <summary>Takes the cheapest offer, as long as every price is in the same currency.</summary>
    internal static string? Cheapest(List<Offer> l)
    {
        if (l.FirstOrDefault(o => o.Free) is { } free) return free.Shop;
        var p = l.Where(o => o.Price != null).Select(o => (o.Shop, Cost: Amount(o.Price!))).ToList(); if (p.Count == 0) return null;
        return p.All(x => x.Cost is { } c && c.Sign == p[0].Cost?.Sign) ? p.MinBy(x => x.Cost!.Value.Much).Shop : p[0].Shop;
    }
    /// <summary>Reads "$1,299.99" and "1.299,99 €" alike.</summary>
    internal static (string Sign, decimal Much)? Amount(string price)
    {
        var n = Regex.Match(price, @"\d[\d.,\s]*"); if (!n.Success) return null; var v = Regex.Replace(n.Value, @"\s", "").TrimEnd('.', ',');
        var cut = v.LastIndexOfAny(['.', ',']); var cents = cut >= 0 && v.Length - cut <= 3 ? v[(cut + 1)..] : ""; var whole = Regex.Replace(cents.Length > 0 ? v[..cut] : v, "[.,]", "");
        return decimal.TryParse(whole + "." + (cents.Length > 0 ? cents : "0"), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? (Regex.Replace(price.Remove(n.Index, n.Length), @"\s", ""), d) : null;
    }
    static string? Plain(string? html) { if (html is null) return null; var t = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim(); return t.Length > 0 ? t : null; }

    // ---------- itch ----------
    [GeneratedRegex(@"18\s?\+|\+\s?18|\b(nsfw|adults?|erotic\w*|hentai|lewd|porn\w*|sex\w*|harem|fetish|nud\w+)\b", RegexOptions.IgnoreCase)] private static partial Regex Grown();
    [GeneratedRegex(@"^https://[a-z0-9_-]+\.itch\.io/[a-z0-9_-]+$", RegexOptions.IgnoreCase)] internal static partial Regex ItchPage();
    static async Task<string> Feed(string list) { using var r = await Net.Http.GetAsync($"https://itch.io/games/{list}.xml"); r.EnsureSuccessStatusCode(); return await r.Content.ReadAsStringAsync(); }
    /// <summary>One of itch's lists of games for Windows and a controller. Its adult games are a list too, and those are left out.</summary>
    static async Task<List<Sold>> Itch(string list) { var all = Feed(list + "/input-gamepad/platform-windows"); var grown = Feed(list + "/input-gamepad/platform-windows/tag-adult"); await Task.WhenAll(all, grown); var no = ReadItch(grown.Result, false).Select(s => s.Id).ToHashSet(); return [.. ReadItch(all.Result).Where(s => !no.Contains(s.Id))]; }
    internal static List<Sold> ReadItch(string xml, bool tidy = true)
    {
        XDocument d; try { d = XDocument.Parse(xml); } catch (System.Xml.XmlException e) { throw new InvalidOperationException("itch: " + e.Message); }
        var l = new List<Sold>();
        foreach (var x in d.Descendants("item"))
        {
            string? V(string k) => x.Element(k)?.Value.Trim() is { Length: > 0 } v ? v : null;
            if (V("plainTitle") is not { } name || V("link") is not { } link || !ItchPage().IsMatch(link)) continue; var about = Plain(V("description")); if (tidy && (Grown().IsMatch(V("title") + " " + about) || Taster().IsMatch(name))) continue;
            var price = V("price"); var free = price is null || Amount(price) is { Much: 0 }; var off = int.TryParse(V("discountpercent"), out var o) ? o : 0; var at = new Uri(link); var pic = V("imageurl"); if (pic?.StartsWith("https://") != true) pic = null;
            l.Add(new() { Id = "itch:" + at.Host.Split('.')[0] + at.AbsolutePath, Name = name, About = about, Pic = pic, Shot = pic, Pad = true, By = at.Host.Split('.')[0], Released = DateTimeOffset.TryParse(V("pubDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToString("yyyy-MM-dd") : null, Offers = [new("itch", link, free ? null : price, off > 0 ? V("fullPrice") : null, off, free, false)] });
        }
        return l;
    }

    // ---------- Legacy Games ----------
    static async Task<List<Sold>> Legacy(string what) { using var d = await Get("https://legacygames.com/wp-json/wc/store/v1/products?_fields=name,slug,prices,images,categories,short_description&" + what); return [.. d.RootElement.EnumerateArray().Select(ReadLegacy).OfType<Sold>()]; }
    internal static Sold? ReadLegacy(JsonElement x)
    {
        var kinds = P(x, "categories") is { ValueKind: JsonValueKind.Array } c ? c.EnumerateArray().Select(k => S(k, "name") ?? "").ToList() : [];
        // The shop also has memberships, gifts that need a code, and packs to put together on its website.
        if (Plain(S(x, "name")) is not { } name || S(x, "slug") is not { } slug || !Regex.IsMatch(slug, "^[a-z0-9-]+$") || !kinds.Any(k => k is "Single Games" || k.EndsWith("Game Packs")) || kinds.Any(k => k is "Giveaway" or "Retail Bonus" or "Membership" or "Make Your Own Pack" or "Hero Club")) return null;
        var p = P(x, "prices"); var unit = (decimal)Math.Pow(10, N(p, "currency_minor_unit")); if (!decimal.TryParse(S(p, "price"), out var now) || now <= 0) return null; var was = decimal.TryParse(S(p, "regular_price"), out var w) ? w : now;
        string Say(decimal v) => System.Net.WebUtility.HtmlDecode(S(p, "currency_symbol") ?? "$") + (v / unit).ToString("0.00", CultureInfo.InvariantCulture); var off = was > now ? (int)Math.Round(100 * (was - now) / was) : 0;
        var pic = P(x, "images") is { ValueKind: JsonValueKind.Array } i ? i.EnumerateArray().Select(v => S(v, "src")).FirstOrDefault(u => u?.StartsWith("https://") == true) : null;
        return new Sold { Id = "legacy:" + slug, Name = name, About = Plain(S(x, "short_description"))?.Replace("\u201a\u00c4\u00f4", "\u2019") /* their texts have apostrophes that were saved wrong */, Pic = pic, Shot = pic, Offers = [new("legacy", slug, Say(now), off > 0 ? Say(was) : null, off, false, false)] };
    }
}
