using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;

namespace Universal.Store;

/// <summary>
/// The library of a TorBox, Real-Debrid, Premiumize or AllDebrid account, after the idea of Debrid Manager for PS5. It reads what is
/// already in the account and gets a link when something is downloaded. It only adds something to an account when the player picks it from a search source of their own.
/// </summary>
internal sealed class Debrid(Settings settings, HttpClient http)
{
    public static readonly Dictionary<string, string> Names = new() { ["torbox"] = "TorBox", ["realdebrid"] = "Real-Debrid", ["premiumize"] = "Premiumize", ["alldebrid"] = "AllDebrid" };
    /// <summary>The ID Real-Debrid publishes for open source programs. Signing in gives each player their own from there on.</summary>
    const string RdOpen = "X245A4XAIBGVM";
    const string Tb = "https://api.torbox.app/v1/api/", Rd = "https://api.real-debrid.com/", Pm = "https://www.premiumize.me/api/", Ad = "https://api.alldebrid.com/";

    /// <summary>A file or folder in an account. Folders that take another question to read are read when they're opened.</summary>
    internal sealed class Node { public string Name = ""; public bool Dir; public long Size; public string Ref = ""; public DateTime? When; public List<Node>? Kids;
        public CloudFile At(string path) => new(path, Name, Dir, Size > 0 ? Size : Sum(), When, !Dir ? Sort(Name).ToString().Trim() : Kids != null ? string.Concat(Under().Select(Sort).Where(c => c != ' ').Distinct()) : null);
        long Sum() => Kids?.Sum(k => k.Size > 0 ? k.Size : k.Sum()) ?? 0; IEnumerable<string> Under() => (Kids ?? []).SelectMany(k => k.Dir ? k.Under() : [k.Name]);
    }
    /// <summary>a for archives, p for programs, d for discs and cartridges.</summary>
    internal static char Sort(string name) => Unpack.Is(name) ? 'a' : Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".msi" ? 'p' : Regex.IsMatch(name, @"\.(iso|chd|cue|bin|gdi|cso|rvz|wbfs|wia|gcm|gcz|wua|wud|wux|rpx|nes|fds|sfc|smc|n64|z64|v64|gb|gbc|gba|nds|3ds|cia|cci|md|gen|sms|gg|32x|pce|ngp|ngc|ws|wsc|a26|a52|a78|lnx|jag|vec|vb|pbp|xiso|pkg|d64|adf|dsk|tap|tzx|st)$", RegexOptions.IgnoreCase) ? 'd' : ' ';
    static DateTime? Date(JsonElement? x, string k) => N(x, k) is > 100_000_000 and < 9_000_000_000 and var n ? DateTime.UnixEpoch.AddSeconds(n) : DateTime.TryParse(S(x, k), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    static Node On(Node n, DateTime? when) { n.When = when; return n; }
    sealed class Shelf { public Node Root = new() { Dir = true }; public DateTime Read; public readonly ConcurrentDictionary<string, Node> Found = new(); }
    readonly ConcurrentDictionary<string, Shelf> shelves = new(); readonly SemaphoreSlim renew = new(1);
    public void Forget(string id) => shelves.TryRemove(id, out _);

    // ---------- asking ----------
    async Task<(int Status, JsonElement Body)> Raw(HttpMethod how, string url, string? key, HttpContent? body, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(40)); using var q = new HttpRequestMessage(how, url) { Content = body }; q.Headers.UserAgent.ParseAdd("Universal"); if (key != null) q.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        try
        {
            using var r = await http.SendAsync(q, limit.Token); var t = await r.Content.ReadAsStringAsync(limit.Token); if (string.IsNullOrWhiteSpace(t)) return ((int)r.StatusCode, default);
            try { using var d = JsonDocument.Parse(t); return ((int)r.StatusCode, d.RootElement.Clone()); } catch (JsonException) { return ((int)r.StatusCode, default); }
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested) { throw new IOException("The service didn't answer. Check the connection and try again.", e); }
    }
    static FormUrlEncodedContent Form(params (string K, string V)[] f) => new(f.Select(x => KeyValuePair.Create(x.K, x.V)));
    static JsonElement? P(JsonElement? x, string k) => x is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
    static string S(JsonElement? x, string k) => P(x, k) is { } v ? v.ValueKind == JsonValueKind.String ? v.GetString()! : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : "" : "";
    static long N(JsonElement? x, string k) => P(x, k) is { } v && (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) || v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.CultureInfo.InvariantCulture, out d)) ? (long)d : 0;
    static bool Yes(JsonElement? x, string k) => P(x, k) is { ValueKind: JsonValueKind.True }; static IEnumerable<JsonElement> L(JsonElement? x) => x is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    /// <summary>One question for the account. Their ways of saying no are different, what the player reads isn't.</summary>
    async Task<JsonElement?> Ask(CloudDrive c, HttpMethod how, string url, HttpContent? body = null, CancellationToken ct = default)
    {
        var (s, j) = await Raw(how, url, await Key(c, ct), body, ct); var name = Names[c.Kind!]; var code = S(P(j, "error"), "code") + S(j, "error") + S(j, "code");
        if (s is 401 || code.StartsWith("AUTH_") || code is "BAD_TOKEN" or "NO_AUTH" or "authentication_failed") throw new IOException($"{name} signed Universal out. Disconnect it and sign in again.");
        if (s == 429) throw new IOException($"{name} is busy. Try again in a minute."); var ok = s is >= 200 and < 300 && c.Kind switch { "torbox" => Yes(j, "success"), "alldebrid" => S(j, "status") == "success", "premiumize" => S(j, "status") != "error", _ => true };
        if (!ok) { Log.Warn($"{c.Kind}: {s} {Regex.Replace(code, "[^A-Za-z_0-9]", "")}"); throw new IOException($"{name} couldn't do that. Your plan may not include it, or the file is gone."); } return c.Kind is "torbox" or "alldebrid" ? P(j, "data") : j.ValueKind == JsonValueKind.Undefined ? null : j;
    }
    /// <summary>Real-Debrid's keys last an hour and are swapped for a new one. The others stay valid.</summary>
    internal async Task<string> Key(CloudDrive c, CancellationToken ct)
    {
        if (c.Refresh is null || c.Until > DateTime.UtcNow.AddMinutes(2)) return c.Password ?? ""; await renew.WaitAsync(ct);
        try
        {
            if (c.Until > DateTime.UtcNow.AddMinutes(2)) return c.Password ?? ""; var (s, j) = await Raw(HttpMethod.Post, Rd + "oauth/v2/token", null, Form(("client_id", c.User), ("client_secret", c.Secret ?? ""), ("code", c.Refresh), ("grant_type", "http://oauth.net/grant_type/device/1.0")), ct);
            if (S(j, "access_token") is not { Length: > 0 } t) throw new IOException(s is 400 or 401 or 403 ? "Real-Debrid signed Universal out. Disconnect it and sign in again." : "The service didn't answer. Check the connection and try again."); Keep(c, j, t); settings.Save(); return t;
        }
        finally { renew.Release(); }
    }
    static void Keep(CloudDrive c, JsonElement j, string token) { c.Password = token; if (S(j, "refresh_token") is { Length: > 0 } r) c.Refresh = r; c.Until = DateTime.UtcNow.AddSeconds(Math.Max(60, N(j, "expires_in"))); }

    // ---------- signing in ----------
    internal sealed record Code(string Kind, string Shown, string Page, string Short, string Device, int Every, DateTime Until);
    /// <summary>A short code the player approves on the service's own page, on this screen or on a phone.</summary>
    public async Task<Code> Start(string kind, CancellationToken ct = default)
    {
        var (s, j) = await Raw(HttpMethod.Get, kind switch { "torbox" => Tb + "user/auth/device/start?app=Universal", "realdebrid" => Rd + $"oauth/v2/device/code?client_id={RdOpen}&new_auth=yes", "alldebrid" => Ad + "v4.1/pin/get", _ => throw new IOException("That service signs in with a key.") }, null, null, ct); var d = kind == "realdebrid" ? j : P(j, "data");
        // Only the service's own page is opened, and only when the address doesn't hold the secret half of the code.
        var (device, shown, page, home) = kind switch { "torbox" => (S(d, "device_code"), S(d, "code"), S(d, "verification_url_complete"), "https://tor.box/link"), "realdebrid" => (S(d, "device_code"), S(d, "user_code"), S(d, "verification_url"), "https://real-debrid.com/device"), _ => (S(d, "check"), S(d, "pin"), S(d, "user_url"), "https://alldebrid.com/pin/") };
        if (device.Length == 0 || shown.Length == 0) throw new IOException($"{Names[kind]} didn't start the sign-in. Try again in a minute."); if (!Uri.TryCreate(page, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host is not ("torbox.app" or "tor.box" or "real-debrid.com" or "alldebrid.com") || page.Contains(device)) page = home;
        return new(kind, shown, page, home, device, (int)Math.Clamp(N(d, "interval"), 5, 30), DateTime.UtcNow.AddSeconds(Math.Clamp(N(d, "expires_in"), 60, 1800)));
    }
    /// <summary>Whether it's been approved yet.</summary>
    internal async Task<CloudDrive?> Approved(Code k, CancellationToken ct)
    {
        var c = new CloudDrive { Id = Guid.NewGuid().ToString("n")[..8], Kind = k.Kind, Name = Names[k.Kind] };
        switch (k.Kind)
        {
            case "torbox":
            {
                var (_, j) = await Raw(HttpMethod.Post, Tb + "user/auth/device/token", null, new StringContent(JsonSerializer.Serialize(new { device_code = k.Device }), Encoding.UTF8, "application/json"), ct); if (!Yes(j, "success")) return null; var d = P(j, "data");
                c.Password = d is { ValueKind: JsonValueKind.String } t ? t.GetString() : new[] { "access_token", "token", "api_key" }.Select(x => S(d, x)).FirstOrDefault(x => x.Length > 0); break;
            }
            case "alldebrid": { var (_, j) = await Raw(HttpMethod.Post, Ad + "v4/pin/check", null, Form(("check", k.Device), ("pin", k.Shown)), ct); c.Password = S(P(j, "data"), "apikey"); break; }
            case "realdebrid":
            {
                var (s, own) = await Raw(HttpMethod.Get, Rd + $"oauth/v2/device/credentials?client_id={RdOpen}&code={Uri.EscapeDataString(k.Device)}", null, null, ct); c.User = S(own, "client_id"); c.Secret = S(own, "client_secret"); if (s != 200 || c.User.Length == 0) return null;
                var (_, j) = await Raw(HttpMethod.Post, Rd + "oauth/v2/token", null, Form(("client_id", c.User), ("client_secret", c.Secret), ("code", k.Device), ("grant_type", "http://oauth.net/grant_type/device/1.0")), ct); if (S(j, "access_token") is { Length: > 0 } t) Keep(c, j, t); break;
            }
        }
        return c.Password is { Length: > 0 } ? c : null;
    }
    /// <summary>With a key from the service's account page. Anything it can't read with that key is refused here.</summary>
    public async Task<CloudDrive> WithKey(string kind, string key) { if (!Names.TryGetValue(kind, out var name)) throw new IOException("Universal doesn't know that service."); var c = new CloudDrive { Id = Guid.NewGuid().ToString("n")[..8], Kind = kind, Name = name, Password = key.Trim() }; try { await Root(c, default); } catch (IOException e) when (e.Message.Contains("signed Universal out")) { throw new IOException($"{name} didn't accept that key."); } return c; }

    // ---------- the library ----------
    async Task<Shelf> Of(CloudDrive c, bool fresh, CancellationToken ct)
    {
        if (shelves.TryGetValue(c.Id, out var s) && DateTime.UtcNow - s.Read < (fresh ? TimeSpan.FromSeconds(20) : TimeSpan.FromMinutes(20))) return s;
        s = new() { Root = await Root(c, ct), Read = DateTime.UtcNow }; return shelves[c.Id] = s;
    }
    async Task<Node> Root(CloudDrive c, CancellationToken ct)
    {
        var l = new List<Node>();
        switch (c.Kind)
        {
            case "torbox":
                foreach (var (kind, id) in new[] { ("torrents", "torrent_id"), ("usenet", "usenet_id"), ("webdl", "web_id") })
                    for (var from = 0; from < 20_000; from += 1000)
                    {
                        var page = L(await Ask(c, HttpMethod.Get, $"{Tb}{kind}/mylist?limit=1000&offset={from}", ct: ct)).ToList();
                        foreach (var x in page.Where(x => Yes(x, "download_finished") && Yes(x, "download_present"))) l.Add(On(Item(S(x, "name"), L(P(x, "files")).Select(f => (S(f, "name") is { Length: > 0 } n ? n : S(f, "short_name"), N(f, "size"), $"{kind}|{id}|{S(x, "id")}|{S(f, "id")}"))), Date(x, "created_at")));
                        if (page.Count < 1000) break;
                    }
                break;
            case "alldebrid":
            {
                var ready = L(P(await Ask(c, HttpMethod.Post, Ad + "v4.1/magnet/status", Form(), ct), "magnets")).Where(m => N(m, "statusCode") == 4).ToList();
                foreach (var some in ready.Chunk(50))
                {
                    var files = L(P(await Ask(c, HttpMethod.Post, Ad + "v4/magnet/files", Form([.. some.Select(m => ("id[]", S(m, "id")))]), ct), "magnets")).DistinctBy(m => S(m, "id")).ToDictionary(m => S(m, "id"), m => P(m, "files"));
                    foreach (var m in some) if (files.TryGetValue(S(m, "id"), out var f)) l.Add(On(Item(S(m, "filename"), Flat(f, "")), Date(m, "completionDate")));
                }
                foreach (var x in L(P(await Ask(c, HttpMethod.Get, Ad + "v4/user/links", ct: ct), "links"))) if (S(x, "link") is { Length: > 0 } link) l.Add(new() { Name = Clean(S(x, "filename")), Size = N(x, "size"), Ref = link, When = Date(x, "date") });
                break;
            }
            case "realdebrid":
                foreach (var what in new[] { "torrents", "downloads" })
                    for (var page = 1; page < 20; page++)
                    {
                        var some = L(await Ask(c, HttpMethod.Get, $"{Rd}rest/1.0/{what}?page={page}&limit=1000", ct: ct)).ToList();
                        foreach (var x in some) if (what == "downloads") l.Add(new() { Name = Clean(S(x, "filename")), Size = N(x, "filesize"), Ref = S(x, "link"), When = Date(x, "generated") }); else if (S(x, "status") == "downloaded") l.Add(new() { Name = Clean(S(x, "filename")), Dir = true, Size = N(x, "bytes"), Ref = S(x, "id"), When = Date(x, "added") });
                        if (some.Count < 1000) break;
                    }
                // What was fetched from an item is listed among the downloads as well. Once is enough.
                l = [.. l.GroupBy(x => (x.Name, x.Dir)).Select(g => g.First())]; break;
            case "premiumize": l = Content(await Ask(c, HttpMethod.Get, Pm + "folder/list", ct: ct)); break;
        }
        return Tidy(new() { Dir = true, Kids = [.. l.Where(x => x.Name.Length > 0 && (x.Dir || x.Ref.Length > 0))] });
    }
    static List<Node> Content(JsonElement? j) => [.. L(P(j, "content")).Select(x => new Node { Name = Clean(S(x, "name")), Dir = S(x, "type") == "folder", Size = N(x, "size"), Ref = S(x, "id"), When = Date(x, "created_at") })];
    static IEnumerable<(string, long, string)> Flat(JsonElement? files, string above) => L(files).SelectMany(f => P(f, "e") is { } inside ? Flat(inside, above + S(f, "n") + "/") : [(above + S(f, "n"), N(f, "s"), S(f, "l"))]);
    static string Clean(string s) => s.Replace('/', ' ').Replace('\\', ' ').Trim(); static string[] Parts(string s) => [.. s.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(p => p is not ("." or ".."))];
    /// <summary>One thing in the account as a folder, or as the file itself when that's all it is.</summary>
    internal static Node Item(string name, IEnumerable<(string Path, long Size, string Ref)> files)
    {
        name = Clean(name); var l = files.Where(f => f.Ref.Length > 0 && Parts(f.Path).Length > 0).ToList(); if (l.Count == 1) return new() { Name = Parts(l[0].Path)[^1], Size = l[0].Size, Ref = l[0].Ref }; var top = new Node { Name = name, Dir = true, Kids = [] };
        foreach (var f in l)
        {
            var parts = Parts(f.Path); if (parts.Length > 1 && l.All(x => Parts(x.Path) is { Length: > 1 } p && p[0] == parts[0])) parts = parts[1..]; var at = top;
            foreach (var p in parts[..^1]) { var next = at.Kids!.FirstOrDefault(k => k.Dir && k.Name == p); if (next is null) at.Kids!.Add(next = new() { Name = p, Dir = true, Kids = [] }); at = next; } at.Kids!.Add(new() { Name = parts[^1], Size = f.Size, Ref = f.Ref });
        }
        return Tidy(top);
    }
    /// <summary>Folders first, by name, and no two called the same, because the name is how they're found again.</summary>
    static Node Tidy(Node n)
    {
        if (n.Kids is null) return n; var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); n.Kids = [.. n.Kids.OrderByDescending(k => k.Dir).ThenBy(k => k.Name, StringComparer.CurrentCultureIgnoreCase)];
        foreach (var k in n.Kids) { var name = k.Name; for (var i = 2; !used.Add(k.Name); i++) k.Name = k.Dir ? $"{name} ({i})" : $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}"; Tidy(k); } return n;
    }
    async Task Open(CloudDrive c, Node n, CancellationToken ct)
    {
        if (!n.Dir || n.Kids != null) return;
        if (c.Kind == "premiumize") n.Kids = Content(await Ask(c, HttpMethod.Get, Pm + "folder/list?id=" + Uri.EscapeDataString(n.Ref), ct: ct));
        else if (c.Kind == "realdebrid")
        {
            var j = await Ask(c, HttpMethod.Get, Rd + "rest/1.0/torrents/info/" + Uri.EscapeDataString(n.Ref), ct: ct); var links = L(P(j, "links")).Select(x => x.GetString()!).ToList(); var files = L(P(j, "files")).Where(f => N(f, "selected") == 1).ToList();
            if (links.Count == files.Count) { var item = Item(n.Name, files.Select((f, i) => (S(f, "path"), N(f, "bytes"), links[i]))); n.Kids = item.Dir ? item.Kids : [item]; }
            else { var l = new List<Node>(); foreach (var link in links) { var u = await Ask(c, HttpMethod.Post, Rd + "rest/1.0/unrestrict/link", Form(("link", link)), ct); l.Add(new() { Name = Clean(S(u, "filename")), Size = N(u, "filesize"), Ref = link }); } n.Kids = l; } // packed together by the service
        }
        else n.Kids = []; Tidy(n);
    }
    async Task<Node> Find(CloudDrive c, string path, bool fresh, CancellationToken ct)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries); var s = await Of(c, fresh, ct); var n = s.Root; if (parts.Length > 0 && s.Found.TryGetValue(parts[0], out var hit)) { n = new() { Dir = true, Kids = [hit] }; parts = parts[1..]; }
        foreach (var p in parts) { await Open(c, n, ct); n = n.Kids?.FirstOrDefault(k => k.Name == p) ?? throw new IOException("That isn't in your account any more."); } await Open(c, n, ct); return n;
    }
    public async Task<List<CloudFile>> List(CloudDrive c, string path, CancellationToken ct = default) { var above = path.Trim('/') is { Length: > 0 } p ? p + "/" : ""; return [.. (await Find(c, path, above.Length == 0, ct)).Kids!.Select(k => k.At(above + k.Name))]; }

    /// <summary>Everything in the account with all these words in its name.</summary>
    public async Task<List<CloudFile>> Search(CloudDrive c, string words, CancellationToken ct = default)
    {
        var s = await Of(c, true, ct); var l = new List<CloudFile>();
        if (c.Kind == "premiumize") { foreach (var n in Content(await Ask(c, HttpMethod.Get, Pm + "folder/search?q=" + Uri.EscapeDataString(words), ct: ct)).Take(200)) { var id = "~" + n.Ref; s.Found[id] = n; l.Add(n.At(id + "/" + n.Name)); } return l; }
        void Look(Node n, string above) { foreach (var k in n.Kids ?? []) if (l.Count < 200) { if (Has(k.Name, words)) l.Add(k.At(above + k.Name)); else Look(k, above + k.Name + "/"); } } Look(s.Root, ""); return l;
    }
    static string Plain(string s) => Regex.Replace(s.Normalize(NormalizationForm.FormD), @"\p{Mn}|['’]", "").ToLowerInvariant();
    internal static bool Has(string name, string words) { var n = " " + Regex.Replace(Plain(name), @"[^\p{L}\p{N}]+", " "); var w = Regex.Split(Plain(words), @"[^\p{L}\p{N}]+").Where(x => x.Length > 0).ToList(); return w.Count > 0 && w.All(x => n.Contains(" " + x)); }

    /// <summary>Puts something in the account. The service fetches it, and it's in the library once that's done.</summary>
    public async Task Add(CloudDrive c, string magnet, CancellationToken ct = default)
    {
        switch (c.Kind)
        {
            case "torbox": await Ask(c, HttpMethod.Post, Tb + "torrents/createtorrent", new MultipartFormDataContent { { new StringContent(magnet), "magnet" } }, ct); break;
            case "premiumize": await Ask(c, HttpMethod.Post, Pm + "transfer/create", Form(("src", magnet)), ct); break;
            case "realdebrid":
            {
                var id = S(await Ask(c, HttpMethod.Post, Rd + "rest/1.0/torrents/addMagnet", Form(("magnet", magnet)), ct), "id"); if (id.Length == 0) throw new IOException("Real-Debrid didn't take that one.");
                // It waits for a choice of files, and only knows them once it has looked.
                for (var i = 0; i < 10; i++) { var s = S(await Ask(c, HttpMethod.Get, Rd + "rest/1.0/torrents/info/" + Uri.EscapeDataString(id), ct: ct), "status"); if (s != "magnet_conversion") break; await Task.Delay(1000, ct); }
                await Ask(c, HttpMethod.Post, Rd + "rest/1.0/torrents/selectFiles/" + Uri.EscapeDataString(id), Form(("files", "all")), ct); break;
            }
            case "alldebrid": if (L(P(await Ask(c, HttpMethod.Post, Ad + "v4/magnet/upload", Form(("magnets[]", magnet)), ct), "magnets")).FirstOrDefault() is var m && (m.ValueKind != JsonValueKind.Object || P(m, "error") != null)) throw new IOException("AllDebrid didn't take that one."); break;
            default: throw new IOException("Connect TorBox, Real-Debrid, Premiumize or AllDebrid first.");
        }
        Forget(c.Id); Log.Info("added to " + c.Kind);
    }

    /// <summary>A direct address for one file, asked for right before it's needed because it runs out. Never written down.</summary>
    public async Task<Uri> Link(CloudDrive c, string path, CancellationToken ct)
    {
        var n = await Find(c, path, false, ct); var url = "";
        switch (c.Kind)
        {
            case "torbox": { var r = n.Ref.Split('|'); url = await Ask(c, HttpMethod.Get, $"{Tb}{r[0]}/requestdl?token={Uri.EscapeDataString(c.Password!)}&{r[1]}={r[2]}&file_id={r[3]}", ct: ct) is { ValueKind: JsonValueKind.String } u ? u.GetString()! : ""; break; }
            case "realdebrid": url = S(await Ask(c, HttpMethod.Post, Rd + "rest/1.0/unrestrict/link", Form(("link", n.Ref)), ct), "download"); break;
            case "premiumize": url = S(await Ask(c, HttpMethod.Get, Pm + "item/details?id=" + Uri.EscapeDataString(n.Ref), ct: ct), "link"); break;
            case "alldebrid":
            {
                var d = await Ask(c, HttpMethod.Post, Ad + "v4/link/unlock", Form(("link", n.Ref)), ct); url = S(d, "link"); // some have to be made ready first
                for (var i = 0; url.Length == 0 && N(d, "delayed") > 0 && i < 24; i++) { await Task.Delay(5000, ct); var w = await Ask(c, HttpMethod.Post, Ad + "v4/link/delayed", Form(("id", S(d, "delayed"))), ct); url = S(w, "link"); if (N(w, "status") == 3) break; } break;
            }
        }
        return Uri.TryCreate(url, UriKind.Absolute, out var to) && to.Scheme == "https" ? to : throw new IOException($"{Names[c.Kind!]} didn't give a link for {n.Name}.");
    }
}
