using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Universal.Core;

namespace Universal.Store;

/// <summary>An account the player connected. Its key is only readable by this Windows account.</summary>
internal sealed class CloudDrive { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string User { get; set; } = ""; [JsonConverter(typeof(Sealed))] public string? Password { get; set; }
    /// <summary>One of the services in <see cref="Debrid"/>.</summary>
    public string? Kind { get; set; } [JsonConverter(typeof(Sealed))] public string? Refresh { get; set; } [JsonConverter(typeof(Sealed))] public string? Secret { get; set; } public DateTime Until { get; set; }
}

/// <summary>
/// Lets a TorBox, Real-Debrid, Premiumize or AllDebrid account fetch a torrent, after the idea of Debrid Manager for PS5: the service gets it, and this PC
/// downloads the result from the service. It only touches what the player sent there from Universal, and never removes anything.
/// </summary>
internal sealed class Debrid(Settings settings, HttpClient http)
{
    public static readonly Dictionary<string, string> Names = new() { ["torbox"] = "TorBox", ["realdebrid"] = "Real-Debrid", ["premiumize"] = "Premiumize", ["alldebrid"] = "AllDebrid" };
    /// <summary>The ID Real-Debrid publishes for open source programs. Signing in gives each player their own from there on.</summary>
    const string RdOpen = "X245A4XAIBGVM";
    const string Tb = "https://api.torbox.app/v1/api/", Rd = "https://api.real-debrid.com/", Pm = "https://www.premiumize.me/api/", Ad = "https://api.alldebrid.com/";

    /// <summary>A file or folder in an account. Folders that take another question to read are read when they're opened.</summary>
    internal sealed class Node { public string Name = ""; public bool Dir; public long Size; public string Ref = ""; public List<Node>? Kids; }
    readonly SemaphoreSlim renew = new(1);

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
    public async Task<CloudDrive> WithKey(string kind, string key) { if (!Names.TryGetValue(kind, out var name)) throw new IOException("Universal doesn't know that service."); var c = new CloudDrive { Id = Guid.NewGuid().ToString("n")[..8], Kind = kind, Name = name, Password = key.Trim() }; try { await Ask(c, HttpMethod.Get, kind switch { "torbox" => Tb + "user/me", "realdebrid" => Rd + "rest/1.0/user", "premiumize" => Pm + "account/info", _ => Ad + "v4/user" }); } catch (IOException e) when (e.Message.Contains("signed Universal out")) { throw new IOException($"{name} didn't accept that key."); } return c; }

    // ---------- what is in an item ----------
    static List<Node> Content(JsonElement? j) => [.. L(P(j, "content")).Select(x => new Node { Name = Clean(S(x, "name")), Dir = S(x, "type") == "folder", Size = N(x, "size"), Ref = S(x, "id") })];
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
    async Task Flatten(CloudDrive c, Node n, string above, List<Piece> l, int depth, CancellationToken ct)
    {
        if (depth > 12 || l.Count > 20_000) throw new IOException("There are too many files in that one."); await Open(c, n, ct); foreach (var k in n.Kids!) if (k.Dir) await Flatten(c, k, above + k.Name + "/", l, depth + 1, ct); else l.Add(new(above + k.Name, k.Size, k.Ref));
    }

    // ---------- fetching a torrent ----------
    internal sealed record Piece(string Path, long Size, string Ref);
    /// <summary>How far the service is. Trouble means it gave up.</summary>
    internal sealed record State(bool Ready, double Part, long Size, string? Name, bool Trouble = false);
    /// <summary>Hands a magnet link to the service and returns what it calls the item.</summary>
    public async Task<string> Add(CloudDrive c, string magnet, CancellationToken ct = default)
    {
        var id = c.Kind switch
        {
            "torbox" => S(await Ask(c, HttpMethod.Post, Tb + "torrents/createtorrent", new MultipartFormDataContent { { new StringContent(magnet), "magnet" } }, ct), "torrent_id"),
            "premiumize" => S(await Ask(c, HttpMethod.Post, Pm + "transfer/create", Form(("src", magnet)), ct), "id"),
            "realdebrid" => S(await Ask(c, HttpMethod.Post, Rd + "rest/1.0/torrents/addMagnet", Form(("magnet", magnet)), ct), "id"),
            // A yes from AllDebrid can still hold a no for the one thing that was asked.
            "alldebrid" => L(P(await Ask(c, HttpMethod.Post, Ad + "v4/magnet/upload", Form(("magnets[]", magnet)), ct), "magnets")).Where(m => P(m, "error") is null).Select(m => S(m, "id")).FirstOrDefault() ?? "",
            _ => throw new IOException("That account isn't connected any more.")
        };
        if (id.Length == 0) throw new IOException($"{Names[c.Kind!]} didn't take that one."); Log.Info("sent to " + c.Kind); return id;
    }
    public async Task<State> Look(CloudDrive c, string id, CancellationToken ct = default)
    {
        switch (c.Kind)
        {
            case "torbox":
            {
                var d = await Ask(c, HttpMethod.Get, $"{Tb}torrents/mylist?id={Uri.EscapeDataString(id)}&bypass_cache=true", ct: ct); if (d is { ValueKind: JsonValueKind.Array }) d = L(d).Cast<JsonElement?>().FirstOrDefault(); var state = S(d, "download_state");
                return new(Yes(d, "download_finished") && Yes(d, "download_present"), D(d, "progress"), N(d, "size"), S(d, "name"), state.Contains("failed") || state.Contains("error") || state == "missingFiles");
            }
            case "realdebrid":
            {
                var d = await Ask(c, HttpMethod.Get, Rd + "rest/1.0/torrents/info/" + Uri.EscapeDataString(id), ct: ct); var s = S(d, "status");
                if (s == "waiting_files_selection") await Ask(c, HttpMethod.Post, Rd + "rest/1.0/torrents/selectFiles/" + Uri.EscapeDataString(id), Form(("files", "all")), ct); // it doesn't begin before it's told which files
                return new(s == "downloaded", D(d, "progress") / 100, N(d, "bytes"), S(d, "filename"), s is "magnet_error" or "error" or "virus" or "dead");
            }
            case "premiumize": { var d = await Transfer(c, id, ct); var s = S(d, "status"); return new(s is "finished" or "seeding", D(d, "progress"), 0, S(d, "name"), s is "error" or "deleted" or "banned" or "timeout"); }
            default: { var m = await Magnet(c, id, ct); var (n, size) = (N(m, "statusCode"), N(m, "size")); return new(n == 4, size > 0 ? (double)N(m, "downloaded") / size : 0, size, S(m, "filename"), n > 4); }
        }
    }
    static double D(JsonElement? x, string k) => P(x, k) is { } v && (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) || v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.CultureInfo.InvariantCulture, out d)) ? d : 0;
    async Task<JsonElement?> Transfer(CloudDrive c, string id, CancellationToken ct) => L(P(await Ask(c, HttpMethod.Get, Pm + "transfer/list", ct: ct), "transfers")).Where(t => S(t, "id") == id).Cast<JsonElement?>().FirstOrDefault() ?? throw new GoneException("That isn't in your account any more.");
    async Task<JsonElement?> Magnet(CloudDrive c, string id, CancellationToken ct) { var l = P(await Ask(c, HttpMethod.Post, Ad + "v4.1/magnet/status", Form(("id", id)), ct), "magnets"); return (l is { ValueKind: JsonValueKind.Object } ? l : L(l).Where(m => S(m, "id") == id).Cast<JsonElement?>().FirstOrDefault()) ?? throw new GoneException("That isn't in your account any more."); }
    /// <summary>The files of an item that's ready.</summary>
    public async Task<List<Piece>> Files(CloudDrive c, string id, CancellationToken ct = default)
    {
        Node top; var l = new List<Piece>();
        switch (c.Kind)
        {
            case "torbox": { var d = await Ask(c, HttpMethod.Get, $"{Tb}torrents/mylist?id={Uri.EscapeDataString(id)}&bypass_cache=true", ct: ct); if (d is { ValueKind: JsonValueKind.Array }) d = L(d).Cast<JsonElement?>().FirstOrDefault(); top = Item(S(d, "name"), L(P(d, "files")).Select(f => (S(f, "name") is { Length: > 0 } n ? n : S(f, "short_name"), N(f, "size"), $"{id}|{S(f, "id")}"))); break; }
            case "realdebrid": top = new() { Name = id, Dir = true, Ref = id }; break;
            case "premiumize":
            {
                var t = await Transfer(c, id, ct); if (S(t, "file_id") is { Length: > 0 } file) { var f = await Ask(c, HttpMethod.Get, Pm + "item/details?id=" + Uri.EscapeDataString(file), ct: ct); top = new() { Name = Clean(S(f, "name")), Size = N(f, "size"), Ref = file }; }
                else top = S(t, "folder_id") is { Length: > 0 } dir ? new() { Dir = true, Ref = dir } : throw new IOException("Premiumize didn't say where it put the files."); break;
            }
            default: { var m = L(P(await Ask(c, HttpMethod.Post, Ad + "v4/magnet/files", Form(("id[]", id)), ct), "magnets")).Cast<JsonElement?>().FirstOrDefault(); top = Item("item", Flat(P(m, "files"), "")); break; }
        }
        if (top.Dir) await Flatten(c, top, "", l, 0, ct); else l.Add(new(top.Name, top.Size, top.Ref)); return l.Count > 0 ? l : throw new IOException("There's nothing in that one.");
    }

    /// <summary>A direct address for one file, asked for right before it's needed because it runs out. Never written down.</summary>
    public async Task<Uri> Link(CloudDrive c, Piece n, CancellationToken ct)
    {
        var url = "";
        switch (c.Kind)
        {
            case "torbox": { var r = n.Ref.Split('|'); url = await Ask(c, HttpMethod.Get, $"{Tb}torrents/requestdl?token={Uri.EscapeDataString(c.Password!)}&torrent_id={r[0]}&file_id={r[1]}", ct: ct) is { ValueKind: JsonValueKind.String } u ? u.GetString()! : ""; break; }
            case "realdebrid": url = S(await Ask(c, HttpMethod.Post, Rd + "rest/1.0/unrestrict/link", Form(("link", n.Ref)), ct), "download"); break;
            case "premiumize": url = S(await Ask(c, HttpMethod.Get, Pm + "item/details?id=" + Uri.EscapeDataString(n.Ref), ct: ct), "link"); break;
            case "alldebrid":
            {
                var d = await Ask(c, HttpMethod.Post, Ad + "v4/link/unlock", Form(("link", n.Ref)), ct); url = S(d, "link"); // some have to be made ready first
                for (var i = 0; url.Length == 0 && N(d, "delayed") > 0 && i < 24; i++) { await Task.Delay(5000, ct); var w = await Ask(c, HttpMethod.Post, Ad + "v4/link/delayed", Form(("id", S(d, "delayed"))), ct); url = S(w, "link"); if (N(w, "status") == 3) break; } break;
            }
        }
        return Uri.TryCreate(url, UriKind.Absolute, out var to) && to.Scheme == "https" ? to : throw new IOException($"{Names[c.Kind!]} didn't give a link for {n.Path.Split('/')[^1]}.");
    }
}
/// <summary>The service no longer has it, so asking again is no use.</summary>
internal sealed class GoneException(string message) : IOException(message);
