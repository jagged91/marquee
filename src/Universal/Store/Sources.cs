using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Universal.Core;

namespace Universal.Store;

/// <summary>A search the player added. The key is only readable by this Windows account.</summary>
internal sealed class SearchSource { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Url { get; set; } = ""; [JsonConverter(typeof(Sealed))] public string? Key { get; set; } }

/// <summary>
/// Searches through addresses the player typed in, over Torznab, the open standard that Prowlarr, Jackett and others speak. Universal comes
/// with no addresses, suggests none, and asks none until the player adds one. What's found goes to the player's own debrid account when they say so.
/// </summary>
internal sealed class Sources(Settings settings, HttpMessageHandler? wire = null)
{
    internal sealed record Offer(string Id, string Name, string From, long Size, int Seeders, DateTime? When);
    sealed record Kept(SearchSource Source, string Name, string? Magnet, string? Link);
    readonly HttpClient http = new(wire ?? new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = TimeSpan.FromSeconds(60) };
    /// <summary>Addresses hold the player's key, so the page only gets a number for each.</summary>
    Dictionary<string, Kept> last = []; static readonly XNamespace T = "http://torznab.com/schemas/2015/feed";

    public async Task Add(string name, string url, string key)
    {
        var u = Cloud.Address(url.Split('?')[0]); var s = new SearchSource { Id = Guid.NewGuid().ToString("n")[..8], Url = u.AbsoluteUri.TrimEnd('/'), Name = name.Trim() is { Length: > 0 } n ? n : u.Host, Key = key.Trim() };
        await Ask(s, "caps", null, default); settings.Sources = [.. settings.Sources, s]; settings.Save(); Log.Info("search source added");
    }
    public void Remove(string id) { settings.Sources = [.. settings.Sources.Where(s => s.Id != id)]; settings.Save(); }

    async Task<XDocument> Ask(SearchSource s, string what, string? words, CancellationToken ct)
    {
        var at = $"{s.Url}?t={what}{(words is null ? "" : "&limit=100&q=" + Uri.EscapeDataString(words))}{(s.Key is { Length: > 0 } k ? "&apikey=" + Uri.EscapeDataString(k) : "")}";
        try
        {
            using var r = await http.GetAsync(at, HttpCompletionOption.ResponseHeadersRead, ct); if ((int)r.StatusCode is 401 or 403) throw new IOException($"{s.Name} didn't accept that key."); if (!r.IsSuccessStatusCode) throw new IOException($"{s.Name} answered with an error ({(int)r.StatusCode}).");
            var x = Read(Encoding.UTF8.GetString(await Bytes(r, 20 << 20, ct)).TrimStart('\uFEFF')); if (x.Root?.Name.LocalName == "error") throw new IOException(x.Root.Attribute("code")?.Value is "100" or "101" or "102" ? $"{s.Name} didn't accept that key." : $"{s.Name} couldn't do that search.");
            if (x.Root?.Name.LocalName != (what == "caps" ? "caps" : "rss")) throw new IOException("That address isn't a Torznab search."); return x;
        }
        catch (XmlException) { throw new IOException("That address isn't a Torznab search."); }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested) { throw new IOException($"{s.Name} didn't answer. Check the address and that it's running."); } // the message of the original could hold the key
    }
    static XDocument Read(string t) { using var x = XmlReader.Create(new StringReader(t), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }); return XDocument.Load(x); }
    static async Task<byte[]> Bytes(HttpResponseMessage r, int most, CancellationToken ct) { await using var i = await r.Content.ReadAsStreamAsync(ct); var m = new MemoryStream(); var b = new byte[1 << 16]; for (int n; (n = await i.ReadAsync(b, ct)) > 0;) { m.Write(b, 0, n); if (m.Length > most) throw new IOException("That answer is too big."); } return m.ToArray(); }

    public async Task<(List<Offer> Offers, List<string> Failed)> Search(string words, CancellationToken ct = default)
    {
        var parts = await Task.WhenAll(settings.Sources.Select(async s => { try { return (s, l: Parse(await Ask(s, "search", words, ct)), bad: false); } catch (IOException e) { Log.Warn("source: " + e.Message); return (s, l: [], bad: true); } }));
        var keep = new Dictionary<string, Kept>(); var offers = new List<Offer>();
        foreach (var (s, l, _) in parts) foreach (var i in l) { var id = (keep.Count + 1).ToString(); keep[id] = new(s, i.Name, i.Magnet, i.Link); offers.Add(new(id, i.Name, s.Name, i.Size, i.Seeders, i.When)); }
        last = keep; return ([.. offers.OrderByDescending(o => o.Seeders).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase)], [.. parts.Where(p => p.bad).Select(p => p.s.Name)]);
    }
    internal sealed record Item(string Name, long Size, int Seeders, DateTime? When, string? Magnet, string? Link);
    internal static List<Item> Parse(XDocument x)
    {
        var l = new List<Item>();
        foreach (var i in x.Descendants("item").Take(200))
        {
            string? Attr(string n) => i.Elements(T + "attr").FirstOrDefault(a => a.Attribute("name")?.Value.Equals(n, StringComparison.OrdinalIgnoreCase) == true)?.Attribute("value")?.Value; var file = i.Element("enclosure");
            var name = i.Element("title")?.Value.Trim() ?? ""; string?[] links = [Attr("magneturl"), file?.Attribute("url")?.Value, i.Element("link")?.Value, i.Element("guid")?.Value];
            var magnet = links.FirstOrDefault(u => u != null && Hash(u) != null) ?? (Attr("infohash") is { } h && Hash("magnet:?xt=urn:btih:" + h) != null ? $"magnet:?xt=urn:btih:{h}&dn={Uri.EscapeDataString(name)}" : null); var link = links[1..3].FirstOrDefault(u => Uri.TryCreate(u, UriKind.Absolute, out var w) && w.Scheme is "http" or "https");
            if (name.Length == 0 || magnet is null && link is null) continue; static long N(string? s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
            l.Add(new(name, N(i.Element("size")?.Value ?? Attr("size") ?? file?.Attribute("length")?.Value), (int)Math.Clamp(N(Attr("seeders")), 0, 1_000_000), DateTimeOffset.TryParse(i.Element("pubDate")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.UtcDateTime : null, magnet, link));
        }
        return l;
    }
    internal static string? Hash(string magnet) => Regex.Match(magnet, @"^magnet:\?(?:.*&)?xt=urn:btih:([0-9a-f]{40}|[a-z2-7]{32})(?:&|$)", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The magnet link for something that was found. Many sources hand out a small file instead, which says the same.</summary>
    public async Task<string> Magnet(string id, CancellationToken ct = default)
    {
        if (!last.TryGetValue(id, out var k)) throw new IOException("Search again first."); if (k.Magnet != null) return k.Magnet; var home = new Uri(k.Source.Url); var at = new Uri(k.Link!);
        try
        {
            for (var hops = 0; hops < 5; hops++)
            {
                // Only the source itself may be on the home network. A result mustn't be able to point at something else there.
                if (at.Authority != home.Authority && (at.Scheme != "https" || Cloud.Home(at.Host))) throw new IOException("The source gave an address that isn't safe to open.");
                using var r = await http.GetAsync(at, HttpCompletionOption.ResponseHeadersRead, ct);
                if ((int)r.StatusCode is 301 or 302 or 303 or 307 or 308 && r.Headers.Location is { } to) { if (Hash(to.OriginalString) != null) return to.OriginalString; at = to.IsAbsoluteUri ? to : new Uri(at, to); if (at.Scheme is not ("http" or "https")) break; continue; }
                if (!r.IsSuccessStatusCode) break; return FromFile(await Bytes(r, 20 << 20, ct));
            }
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested) { }
        throw new IOException($"{k.Source.Name} didn't give a link for that one.");
    }
    /// <summary>Reads just enough of a torrent file: the part its number is made from, its name and its trackers.</summary>
    internal static string FromFile(byte[] b)
    {
        static IOException Bad() => new("The source didn't give a torrent file."); var at = 0; (int From, int To)? info = null; string? name = null; var trackers = new List<string>();
        byte[] Text() { var colon = Array.IndexOf(b, (byte)':', at); if (colon < 0 || colon - at > 9 || !int.TryParse(Encoding.ASCII.GetString(b, at, colon - at), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > b.Length - colon - 1) throw Bad(); at = colon + 1 + n; return b[(colon + 1)..at]; }
        void Any(string path, int depth)
        {
            if (at >= b.Length || depth > 40) throw Bad(); var c = b[at];
            if (c == 'i') { at = Array.IndexOf(b, (byte)'e', at) + 1; if (at == 0) throw Bad(); }
            else if (c == 'l') { at++; while (at < b.Length && b[at] != 'e') Any(path, depth + 1); if (at++ >= b.Length) throw Bad(); }
            else if (c == 'd') { at++; while (at < b.Length && b[at] != 'e') { var key = Encoding.UTF8.GetString(Text()); var from = at; Any(depth == 0 ? key : path + "/" + key, depth + 1); if (depth == 0 && key == "info") info = (from, at); } if (at++ >= b.Length) throw Bad(); }
            else { var t = Text(); if (path == "info/name") name ??= Encoding.UTF8.GetString(t); else if (path is "announce" or "announce-list" && trackers.Count < 20) trackers.Add(Encoding.UTF8.GetString(t)); }
        }
        if (b.Length == 0 || b[0] != 'd') throw Bad(); Any("", 0); if (info is not { } i) throw Bad();
        return $"magnet:?xt=urn:btih:{Convert.ToHexStringLower(SHA1.HashData(b.AsSpan(i.From, i.To - i.From)))}{(name is null ? "" : "&dn=" + Uri.EscapeDataString(name))}{string.Concat(trackers.Distinct().Select(t => "&tr=" + Uri.EscapeDataString(t)))}";
    }
}
