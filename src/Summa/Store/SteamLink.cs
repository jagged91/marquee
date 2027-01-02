using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Summa.Core;
using Summa.Library;

namespace Summa.Store;

/// <summary>A sign-in that's approved on a phone. Show is what the phone scans, Code and At are for typing it instead. Done finishes once it's approved, and calls New when the code changes.</summary>
internal sealed record Pairing(string Show, string? Code, string? At, Func<Action<string>, CancellationToken, Task> Done);

/// <summary>
/// Has Steam install games in the background, the way its website and phone app do it: Steam's servers pass the request on to the Steam app on
/// this PC. The player approves the sign-in by scanning a code with the Steam app, so there's no password to type. Steam doesn't document
/// this, so anything that doesn't work ends in Steam's own install window.
/// </summary>
internal sealed class SteamLink
{
    sealed class Kept { public string Id { get; set; } = ""; [JsonConverter(typeof(Sealed))] public string? Pass { get; set; } public DateTime Listed { get; set; } }
    static string Where => Path.Combine(Paths.Data, "direct", "steam-account.json");
    static readonly HttpClient web = new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = TimeSpan.FromSeconds(30) };
    /// <summary>A stand-in for Steam's servers while testing.</summary>
    static readonly string? Pretend = Paths.Testing ? Environment.GetEnvironmentVariable("SUMMA_TEST_STEAMWEB") : null;
    static string Url(string at) => Pretend is { } p ? p + "/" + at : "https://" + at;
    readonly Dictionary<string, (string Token, DateTime Until)> tokens = []; readonly SemaphoreSlim one = new(1); Kept? kept = Json.Load<Kept>(Where);
    public static bool Here => Stores.SteamDir != null || Pretend != null;
    public bool On => kept?.Pass is { Length: > 0 }; public object? State => Here ? new { on = On, by = (string?)null } : null;
    public event Action<Job>? Changed;

    static string? S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;
    static async Task<JsonElement> Call(HttpMethod how, string what, Dictionary<string, string> with, CancellationToken ct)
    {
        try
        {
            using var body = new FormUrlEncodedContent(with); using var q = new HttpRequestMessage(how, Url("api.steampowered.com/" + what + "/v1/") + (how == HttpMethod.Get ? "?" + await body.ReadAsStringAsync(ct) : "")); if (how == HttpMethod.Post) q.Content = body;
            using var r = await web.SendAsync(q, ct); if ((int)r.StatusCode is 401 or 403) throw new UnauthorizedAccessException(); r.EnsureSuccessStatusCode(); var t = await r.Content.ReadAsStringAsync(ct); if (t.Length == 0) return default; var j = JsonDocument.Parse(t).RootElement; return j.ValueKind == JsonValueKind.Object && j.TryGetProperty("response", out var a) ? a : j;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !ct.IsCancellationRequested) { throw new IOException("Steam didn't answer. Try again in a moment.", e); }
    }

    // ---------- signing in ----------
    public async Task<Pairing> Pair(CancellationToken ct)
    {
        async Task<JsonElement> Begin() => await Call(HttpMethod.Post, "IAuthenticationService/BeginAuthSessionViaQR", new() { ["input_json"] = JsonSerializer.Serialize(new { device_friendly_name = "Summa", platform_type = 2, device_details = new { device_friendly_name = "Summa", platform_type = 2 }, website_id = "Community" }) }, ct);
        var s = await Begin(); if (S(s, "challenge_url") is not { } show || !Shown(show)) throw new IOException("Steam didn't answer. Try again in a moment.");
        return new(show, null, null, async (New, stop) =>
        {
            string id = S(s, "client_id")!, key = S(s, "request_id")!; var every = TimeSpan.FromSeconds(Math.Clamp(s.TryGetProperty("interval", out var i) && i.ValueKind == JsonValueKind.Number ? i.GetDouble() : 5, Pretend is null ? 2 : .2, 15)); var until = DateTime.Now.AddMinutes(15);
            while (true)
            {
                await Task.Delay(every, stop); if (DateTime.Now > until) throw new IOException("The code ran out. Try again.");
                var p = await Call(HttpMethod.Post, "IAuthenticationService/PollAuthSessionStatus", new() { ["input_json"] = JsonSerializer.Serialize(new { client_id = id, request_id = key }) }, stop);
                if (S(p, "refresh_token") is { Length: > 0 } pass) { if (Who(pass) is not { } who) throw new IOException("The sign-in didn't work. Try again."); kept = new() { Id = who, Pass = pass }; lock (tokens) tokens.Clear(); Save(); try { await Token("steamcommunity.com", stop); } catch { Forget(); throw; } Log.Info("signed in to steam"); return; }
                if (S(p, "new_client_id") is { Length: > 1 } fresh) id = fresh; if (S(p, "new_challenge_url") is { } next && Shown(next)) New(next);
                // An empty answer means that Steam dropped this code. A new one takes its place.
                if (p.ValueKind != JsonValueKind.Object || !p.EnumerateObject().Any()) { var b = await Begin(); if (S(b, "challenge_url") is { } again && Shown(again)) { id = S(b, "client_id")!; key = S(b, "request_id")!; New(again); } }
            }
        });
    }
    /// <summary>The other way in: Steam's own sign-in page in Summa's browser. It ends in the same key, kept in a cookie.</summary>
    public async Task<bool> FromPage(string cookies, CancellationToken ct)
    {
        var key = Uri.UnescapeDataString(Regex.Match(cookies, @"(?:^|; )steamRefresh_steam=([^;]+)").Groups[1].Value).Split("||").Last(); if (Who(key) is not { } who) return false; kept = new() { Id = who, Pass = key };
        lock (tokens) tokens.Clear(); Save(); try { await Token("steamcommunity.com", ct); } catch { Forget(); throw; } Log.Info("signed in to steam on its page"); return true;
    }
    static bool Shown(string u) => u.StartsWith("https://s.team/", StringComparison.Ordinal) && u.Length <= 100;
    void Save() { Directory.CreateDirectory(Path.GetDirectoryName(Where)!); Json.Save(Where, kept!); }
    void Forget() { kept = null; lock (tokens) tokens.Clear(); File.Delete(Where); File.Delete(Where + ".bak"); }
    public void SignOut() { Forget(); Log.Info("signed out of steam"); }

    /// <summary>What's inside one of Steam's keys: whose it is and how long it lasts.</summary>
    static JsonElement Inside(string key) { try { var p = key.Split('.')[1].Replace('-', '+').Replace('_', '/'); return JsonDocument.Parse(Convert.FromBase64String(p.PadRight((p.Length + 3) / 4 * 4, '='))).RootElement; } catch (Exception e) when (e is FormatException or JsonException or IndexOutOfRangeException) { return default; } }
    internal static string? Who(string key) => S(Inside(key), "sub") is { } s && Regex.IsMatch(s, @"^\d{17}$") ? s : null;
    internal static DateTime Until(string key) => long.TryParse(S(Inside(key), "exp"), out var t) ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : DateTime.UtcNow.AddHours(1);
    /// <summary>A short-lived key for one of Steam's sites, got the way its sign-in page does it.</summary>
    async Task<string> Token(string site, CancellationToken ct)
    {
        await one.WaitAsync(ct);
        try
        {
            lock (tokens) if (tokens.TryGetValue(site, out var t) && t.Until > DateTime.UtcNow.AddMinutes(5)) return t.Token; if (kept?.Pass is not { } pass) throw Again();
            var visit = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
            async Task<HttpResponseMessage> Post(string at, IEnumerable<(string, string)> fields)
            {
                var f = new MultipartFormDataContent(); foreach (var (k, v) in fields) f.Add(new StringContent(v), k); using var q = new HttpRequestMessage(HttpMethod.Post, at) { Content = f }; q.Headers.TryAddWithoutValidation("Origin", "https://" + site); q.Headers.Referrer = new("https://" + site + "/"); q.Headers.TryAddWithoutValidation("Cookie", "sessionid=" + visit);
                try { return await web.SendAsync(q, ct); } catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException && !ct.IsCancellationRequested) { throw new IOException("Steam didn't answer. Try again in a moment.", e); }
            }
            JsonElement to;
            using (var r = await Post(Url("login.steampowered.com/jwt/finalizelogin"), [("nonce", pass), ("sessionid", visit), ("redir", $"https://{site}/login/home/?goto=")]))
            { try { to = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement; } catch (JsonException) { throw new IOException("Steam didn't answer. Try again in a moment."); } }
            if (!to.TryGetProperty("transfer_info", out var l) || l.ValueKind != JsonValueKind.Array) throw Again();
            foreach (var x in l.EnumerateArray())
            {
                if (S(x, "url") is not { } at || !Uri.TryCreate(at, UriKind.Absolute, out var u) || u.Host != site || u.Scheme != "https" || !x.TryGetProperty("params", out var ps)) continue;
                using var r = await Post(Url(u.Host + u.PathAndQuery), ps.EnumerateObject().Select(y => (y.Name, y.Value.ToString())).Append(("steamID", kept.Id)));
                if (r.Headers.TryGetValues("Set-Cookie", out var c) && c.Select(Key).FirstOrDefault(y => y != null) is { } got) { lock (tokens) tokens[site] = (got, Until(got)); return got; }
            }
            throw Again();
        }
        finally { one.Release(); }
    }
    internal static string? Key(string cookie) => Regex.Match(cookie, @"^steamLoginSecure=([^;]+)") is { Success: true } m && Uri.UnescapeDataString(m.Groups[1].Value).Split("||") is [_, { Length: > 20 } key] ? key : null;
    static IOException Again() => new("The store wants you to sign in again. Do that in Settings, Stores.");
    async Task<JsonElement> Ask(HttpMethod how, string what, CancellationToken ct, params (string, string)[] with)
    {
        for (var i = 0; ; i++)
            try { var t = await Token("steamcommunity.com", ct); var d = with.ToDictionary(x => x.Item1, x => x.Item2); d["access_token"] = t; return await Call(how, what, d, ct); }
            catch (UnauthorizedAccessException) { if (i > 0) throw Again(); lock (tokens) tokens.Clear(); }
    }

    /// <summary>Everything on the account, about once a day or when asked for.</summary>
    public async Task<int> List(bool now, CancellationToken ct = default)
    {
        if (kept is not { } k || !now && DateTime.Now - k.Listed < TimeSpan.FromHours(20)) return -1; var t = await Token("store.steampowered.com", ct);
        try { var n = Owned.SteamAccount(await Call(HttpMethod.Get, "IPlayerService/GetOwnedGames", new() { ["access_token"] = t, ["steamid"] = k.Id, ["include_appinfo"] = "true", ["include_played_free_games"] = "true" }, ct)); k.Listed = DateTime.Now; if (kept == k) Save(); Log.Info($"steam: {n} games on the account"); return n; }
        catch (UnauthorizedAccessException) { throw Again(); }
    }

    // ---------- installing ----------
    /// <summary>Steam on this PC, started quietly if it isn't running. Steam goes by the PC's name.</summary>
    async Task<string> Mine(CancellationToken ct)
    {
        if (Pretend is null && !SteamBridge.SteamRunning && Stores.SteamDir is { } d) { Log.Info("starting steam quietly"); Process.Start(new ProcessStartInfo(Path.Combine(d, "steam.exe"), "-silent") { UseShellExecute = true })?.Dispose(); }
        for (var until = DateTime.Now.AddSeconds(75); ; await Task.Delay(3000, ct))
        {
            var l = await Ask(HttpMethod.Get, "IClientCommService/GetAllClientLogonInfo", ct); if (Session(l, Environment.MachineName) is { } id) return id;
            if (DateTime.Now > until || Pretend != null) throw new IOException("Steam on this PC isn't signed in to that account.");
        }
    }
    internal static string? Session(JsonElement l, string machine) => l.ValueKind == JsonValueKind.Object && l.TryGetProperty("sessions", out var s) && s.ValueKind == JsonValueKind.Array ? s.EnumerateArray().Where(x => string.Equals(S(x, "machine_name"), machine, StringComparison.OrdinalIgnoreCase)).Select(x => S(x, "client_instanceid")).FirstOrDefault(x => x is { Length: > 1 }) : null;
    /// <summary>Asks for a game and waits until Steam has started on it. Following it from there is the same as for any Steam download.</summary>
    public async Task Get(Entry e, CancellationToken ct = default)
    {
        var app = e.SteamAppId ?? throw new IOException("Summa doesn't know where to install this from."); var j = new Job { Repo = "steam:" + app, Name = e.Name, Stage = "looking" }; Changed?.Invoke(j);
        try
        {
            var me = await Mine(ct); await Ask(HttpMethod.Post, "IClientCommService/InstallClientApp", ct, ("appid", app), ("client_instanceid", me));
            for (var i = 0; i < 60; i++) { if (Downloads.Started(app)) { Log.Info($"steam took '{e.Name}' in the background"); return; } await Task.Delay(500, ct); }
            throw new IOException("Steam didn't start on it.");
        }
        catch { j.Error = "Cancelled"; Changed?.Invoke(j); throw; }
    }
    public async Task Move(string app, bool on) { await Ask(HttpMethod.Post, "IClientCommService/SetClientAppUpdateState", default, ("appid", app), ("action", on ? "1" : "0"), ("client_instanceid", await Mine(default))); }
    /// <summary>Calls off a new install. Steam takes away what it had of it.</summary>
    public async Task Cancel(string app) { if (!Downloads.Fresh(app)) throw new IOException("That one is an update. Steam finishes it."); await Ask(HttpMethod.Post, "IClientCommService/UninstallClientApp", default, ("appid", app), ("client_instanceid", await Mine(default))); }
}
