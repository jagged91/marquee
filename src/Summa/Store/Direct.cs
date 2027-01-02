using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Summa.Core;
using Summa.Library;
using Summa.Recomps;

namespace Summa.Store;

/// <summary>
/// Installs games from Epic, GOG and Amazon without their apps. The stores offer no way to do that, so each one goes through an open-source
/// helper made for it, fetched in one exact version and checked. The player signs in on the store's own page and Summa only passes on the
/// one-time code that page gives out. A store nobody signed in to, and every other store, goes on working through its own app.
/// </summary>
internal sealed class Direct : IDisposable
{
    /// <param name="Sha">The checksum the project's release page gives for this file. Anything else is thrown away.</param>
    internal sealed record Helper(string Store, string Name, string Version, string Url, long Size, string Sha);
    public static readonly Helper[] Helpers =
    [
        new("epic", "legendary", "0.21.1", "https://github.com/legendary-gl/legendary/releases/download/0.21.1/legendary_windows_x64.exe", 17654404, "6be77857dc0a6dd33ea7442ce8b5291944ec6da53757f81ca95b57ce794baf5b"),
        new("gog", "gogdl", "1.4.1", "https://github.com/Heroic-Games-Launcher/heroic-gogdl/releases/download/v1.4.1/gogdl_windows_x86_64.exe", 12474370, "ae91ff7fd5dab8d1231b374cfe6f4c8802cee26a20016f2f34b527df033f1861"),
        new("amazon", "nile", "1.2.0", "https://github.com/imLinguin/nile/releases/download/v1.2.0/nile_windows_x86_64.exe", 12386046, "6531790c59f78cea4a8743bf0582d5afda7fb887f5c143391d7339ad0f42ab88"),
    ];
    public static bool Covers(string store) => Helpers.Any(h => h.Store == store);
    static Helper For(string store) => Helpers.FirstOrDefault(h => h.Store == store) ?? throw new IOException("Summa can't install from that store by itself.");

    /// <summary>A game on the player's account. Link is what its store's own app calls it.</summary>
    internal sealed class Game { public string App { get; set; } = ""; public string Name { get; set; } = ""; public string? Link { get; set; } public string? Version { get; set; } public string? About { get; set; } public string? By { get; set; } public string? Cover { get; set; } public string? Hero { get; set; } }
    internal sealed class Shelf { public DateTime At { get; set; } public List<Game> Games { get; set; } = []; }
    /// <summary>Something to run once before the first start, like a runtime. The same runtime isn't installed twice.</summary>
    internal sealed record Step(string? Key, string Exe, string Args);
    /// <summary>A game Summa installed.</summary>
    internal sealed class Got { public string Store { get; set; } = ""; public string App { get; set; } = ""; public string Name { get; set; } = ""; public string Dir { get; set; } = ""; public string Version { get; set; } = ""; public long Size { get; set; } public string? Exe { get; set; } public string? Args { get; set; } public string? Cwd { get; set; } public List<Step> Steps { get; set; } = []; }
    /// <summary>A game to get or update. Made says the folder is Summa's to clear away if this is called off.</summary>
    internal sealed class Want { public string Store { get; set; } = ""; public string App { get; set; } = ""; public string Name { get; set; } = ""; public string Dir { get; set; } = ""; public bool Update { get; set; } public bool Made { get; set; } public bool Paused { get; set; } }

    // ---------- what's kept ----------
    static string Root => Path.Combine(Paths.Data, "direct");
    static string Home(string store) => Path.Combine(Root, store);
    static string GotPath => Path.Combine(Root, "games.json"); static string QueuePath => Path.Combine(Root, "queue.json"); static string DonePath => Path.Combine(Root, "done.json");
    static string ShelfPath(string store) => Path.Combine(Root, store + ".json");
    static string Key(string store, string app) => store + ":" + app;
    static string Repo(string store, string app) => "direct:" + Key(store, app);
    static string IdOf(string store, string app) => Util.Hash(Key(store, app));
    static readonly object files = new();
    static List<Got> Have() { lock (files) return Json.Load<List<Got>>(GotPath) ?? []; }
    static List<Want> Coming() { lock (files) return Json.Load<List<Want>>(QueuePath) ?? []; }
    static Shelf? On(string store) { lock (files) return Json.Load<Shelf>(ShelfPath(store)); }
    public static Got? Find(string id) => Have().FirstOrDefault(g => IdOf(g.Store, g.App) == id);

    /// <summary>What Summa installed, for the library.</summary>
    public static IEnumerable<Entry> Installed() => Have().Where(g => Directory.Exists(g.Dir)).Select(g => new Entry
    {
        Id = IdOf(g.Store, g.App), Name = Stores.Trim(g.Name), Kind = Kind.Game, Source = g.Store, InstallDir = g.Dir, Size = g.Size, Launch = new() { Type = "direct", Target = Key(g.Store, g.App) },
    });
    /// <summary>What's on the accounts the player signed in to. The links lead to the store's own app, for when this doesn't work.</summary>
    public static IEnumerable<Entry> Owned()
    {
        foreach (var h in Helpers)
            foreach (var g in On(h.Store)?.Games ?? [])
            {
                var id = IdOf(h.Store, g.App); var (get, play) = h.Store switch { "epic" => ($"com.epicgames.launcher://apps/{g.Link}?action=install", $"com.epicgames.launcher://apps/{g.Link}?action=launch&silent=true"), "gog" => ("goggalaxy://openGameView/" + g.App, "goggalaxy://openGameView/" + g.App), _ => ("amazon-games://install/" + g.App, "amazon-games://play/" + g.App) };
                Library.Owned.Seeds.TryAdd(id, new Meta { About = g.About, Developers = g.By is { } by ? [by] : null, Cover = g.Cover, Hero = g.Hero, From = h.Store switch { "epic" => "Epic Games Store", "gog" => "GOG", _ => "Amazon Games" } });
                yield return new Entry { Id = id, Name = Stores.Trim(g.Name), Kind = Kind.Game, Source = h.Store, Installed = false, InstallUri = get, Launch = new() { Type = "uri", Target = play } };
            }
    }
    /// <summary>Folders with half a game in them. The library leaves them alone.</summary>
    public static IEnumerable<string> Unfinished() => Coming().Where(w => !w.Update).Select(w => w.Dir);

    readonly Settings settings; readonly object gate = new(); readonly List<Want> queue; readonly Dictionary<string, Job> jobs = []; readonly Dictionary<string, CancellationTokenSource> running = []; readonly Dictionary<string, SemaphoreSlim> fetching = Helpers.ToDictionary(h => h.Store, _ => new SemaphoreSlim(1)); readonly CancellationTokenSource gone = new(); int pumping;
    public Func<bool> Playing = () => false; public event Action<Job>? Changed;
    /// <summary>The library should look again: a game arrived or left, or an account did.</summary>
    public Func<Task> Look = () => Task.CompletedTask;
    public Direct(Settings s) { settings = s; queue = Coming(); foreach (var w in queue) jobs[Repo(w.Store, w.App)] = JobOf(w, w.Paused ? "paused" : "queued"); }
    public List<Job> Jobs { get { lock (gate) return [.. jobs.Values.Where(j => j.Stage != "done" && j.Error is null)]; } }
    public void Dispose() { gone.Cancel(); lock (gate) foreach (var c in running.Values) c.Cancel(); }
    static Job JobOf(Want w, string stage) => new() { Repo = Repo(w.Store, w.App), Name = w.Name, Stage = stage };
    static void Keep<T>(string path, T what) { lock (files) { Directory.CreateDirectory(Root); Json.Save(path, what); } }
    void KeepQueue() { lock (gate) Keep(QueuePath, queue); }
    static void KeepGot(Func<List<Got>, IEnumerable<Got>> change) { lock (files) Keep(GotPath, change(Have()).ToList()); }

    // ---------- the helpers ----------
    /// <summary>Stand-ins for the helpers while testing: epic.cmd, gog.cmd and amazon.cmd in this folder.</summary>
    static readonly string? Pretend = Paths.Testing ? Environment.GetEnvironmentVariable("SUMMA_TEST_DIRECT") : null;
    public static bool Pretending => Pretend != null;
    static string Exe(Helper h) => Pretend is { } p ? Path.Combine(p, h.Store + ".cmd") : Path.Combine(Home(h.Store), $"{h.Name}-{h.Version}.exe");
    async Task Fetch(Helper h, CancellationToken ct)
    {
        if (File.Exists(Exe(h))) return; if (Paths.Testing) throw new IOException("Helpers aren't fetched while testing.");
        await fetching[h.Store].WaitAsync(ct);
        try
        {
            if (File.Exists(Exe(h))) return; Directory.CreateDirectory(Home(h.Store)); var part = Exe(h) + ".part";
            try { await StoreService.Download(new(h.Name, h.Url, h.Size, "sha256:" + h.Sha), part, new(), null, ct); foreach (var old in Directory.GetFiles(Home(h.Store), h.Name + "-*.exe")) File.Delete(old); File.Move(part, Exe(h)); Log.Info($"{h.Name} {h.Version} is here"); }
            catch (HttpRequestException e) { throw new IOException("The download didn't work. Check the internet connection and try again.", e); }
            finally { File.Delete(part); }
        }
        finally { fetching[h.Store].Release(); }
    }
    static string Auth => Path.Combine(Home("gog"), "auth.json");
    internal sealed record Answer(int Code, string Out, List<string> Trouble);
    /// <summary>Runs a helper to its end. It and everything it starts go away with Summa or when this is called off.</summary>
    async Task<Answer> Run(string store, string[] args, CancellationToken ct, Action<string>? line = null)
    {
        var h = For(store); await Fetch(h, ct); Directory.CreateDirectory(Home(store));
        var s = new ProcessStartInfo(Exe(h)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Home(store) };
        if (store == "gog") { s.ArgumentList.Add("--auth-config-path"); s.ArgumentList.Add(Auth); } foreach (var a in args) s.ArgumentList.Add(a);
        s.Environment[store switch { "epic" => "LEGENDARY_CONFIG_PATH", "gog" => "GOGDL_CONFIG_PATH", _ => "NILE_CONFIG_PATH" }] = Home(store); s.Environment["PYTHONUTF8"] = "1"; s.Environment["PYTHONUNBUFFERED"] = "1";
        using var tree = new ProcessTree(); using var p = Process.Start(s) ?? throw new IOException("The helper didn't start."); tree.Add(p); p.StandardInput.Close();
        var text = new StringBuilder(); var trouble = new List<string>();
        // What they print on the normal channel can hold a sign-in key, so it's never written to the log.
        async Task Read(StreamReader r, bool keep) { while (await r.ReadLineAsync(ct) is { } l) { if (keep) lock (text) text.AppendLine(l); if (Bad(l)) lock (trouble) { trouble.Add(l.Trim()); } line?.Invoke(l); } }
        try { await Task.WhenAll(Read(p.StandardOutput, true), Read(p.StandardError, false)); await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { tree.Kill(); try { p.WaitForExit(5000); } catch (InvalidOperationException) { } throw; }
        if (p.ExitCode != 0 || trouble.Count > 0) Log.Warn($"{h.Name} {args.FirstOrDefault(a => !a.StartsWith('-'))} ended with {p.ExitCode}: {string.Join(" | ", trouble.TakeLast(4))}");
        return new(p.ExitCode, text.ToString(), trouble);
    }
    internal static bool Bad(string l) => Regex.IsMatch(l, @"\b(ERROR|CRITICAL|FATAL)\b|^ ! Failure:|^Unable to proceed|^Checksum error|No saved credentials|User not logged in");
    /// <summary>What went wrong, in words for the player.</summary>
    internal static string Said(Answer a)
    {
        var t = string.Join("\n", a.Trouble).ToLowerInvariant();
        return t.Contains("space") ? "There isn't enough free space for it there." : Regex.IsMatch(t, "login|logged in|credential|unauthori[sz]ed|401") ? "The store wants you to sign in again. Do that in Settings, Stores." : t.Contains("third-party store") ? "This one only installs through another store's app." : t.Contains("write access") || t.Contains("permission") ? "Summa isn't allowed to write to that folder. Choose another one." : t.Contains("checksum") ? "Some files arrived damaged. Try again." : "The store's servers didn't deliver it. Try again, or install it with the store's own app.";
    }
    /// <summary>The line with the answer in it. Helpers print other things around it.</summary>
    internal static JsonElement? Json1(string text)
    {
        foreach (var l in text.Split('\n').Reverse()) if (l.TrimStart() is ['{' or '[', ..] t) try { return JsonDocument.Parse(t).RootElement; } catch (JsonException) { }
        return null;
    }
    static string? S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;
    static long N(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;
    static JsonElement P(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;
    static IEnumerable<JsonElement> L(JsonElement e, string k) => P(e, k) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];
    static JsonElement? Read(string file) { try { return File.Exists(file) ? JsonDocument.Parse(File.ReadAllText(file)).RootElement : null; } catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Log.Warn($"{Path.GetFileName(file)}: {e.Message}"); return null; } }

    // ---------- signing in ----------
    public static bool SignedIn(string store) => Covers(store) && On(store) != null;
    public object? State(string store) => Covers(store) ? new { on = SignedIn(store), by = For(store).Name } : null;
    /// <param name="Page">The store's own sign-in page.</param>
    /// <param name="Code">The one-time code, once the page's address holds it.</param>
    /// <param name="Script">For a page that shows the code instead. It runs only where On says.</param>
    internal sealed record Door(string Store, string Page, Func<Uri, string?> Code, Func<Uri, bool> On, string Script, string[] With);
    static readonly string? TestPage = Paths.Testing ? Environment.GetEnvironmentVariable("SUMMA_TEST_SIGNIN") : null;
    static bool At(Uri u, string host) => u.Scheme == "https" && (u.Host == host || u.Host.EndsWith("." + host, StringComparison.Ordinal)) || TestPage != null && u.IsLoopback;
    internal const string EpicCode = """(() => { const m = /"authorizationCode"\s*:\s*"([0-9a-f]{32})"/.exec(document.body ? document.body.innerText : ""); return m ? [m[1]] : []; })()""";
    internal static string? Query(Uri u, string name) => u.Query.TrimStart('?').Split('&').Select(x => x.Split('=', 2)).Where(x => x.Length == 2 && Uri.UnescapeDataString(x[0]) == name).Select(x => Uri.UnescapeDataString(x[1])).FirstOrDefault(v => Regex.IsMatch(v, @"^[\w.~-]{8,4096}$"));
    public async Task<Door> Open(string store, CancellationToken ct)
    {
        await Fetch(For(store), ct);
        if (store == "epic") return new(store, TestPage is { } t ? t + "/epic" : "https://www.epicgames.com/id/login?redirectUrl=" + Uri.EscapeDataString("https://www.epicgames.com/id/api/redirect?clientId=34a02cf8f4414e29b15921876da36f9a&responseType=code"), _ => null, u => At(u, "www.epicgames.com") && u.AbsolutePath == "/id/api/redirect", EpicCode, []);
        if (store == "gog") return new(store, TestPage is { } t ? t + "/gog" : "https://auth.gog.com/auth?client_id=46899977096215655&redirect_uri=https%3A%2F%2Fembed.gog.com%2Fon_login_success%3Forigin%3Dclient&response_type=code&layout=client2", u => At(u, "embed.gog.com") && u.AbsolutePath == "/on_login_success" ? Query(u, "code") : null, _ => false, "[]", []);
        var a = await Run(store, ["auth", "--login", "--non-interactive"], ct); var j = Json1(a.Out) ?? throw new IOException(Said(a)); var page = S(j, "url") ?? "";
        if (TestPage is null && !(Uri.TryCreate(page, UriKind.Absolute, out var p) && At(p, "amazon.com"))) throw new IOException(Said(a));
        return new(store, TestPage is { } x ? x + "/amazon" : page, u => At(u, "amazon.com") ? Query(u, "openid.oa2.authorization_code") : null, _ => false, "[]", ["--client-id=" + S(j, "client_id"), "--code-verifier=" + S(j, "code_verifier"), "--serial=" + S(j, "serial")]);
    }
    /// <summary>
    /// Amazon can also be approved on a phone, like its TV apps. The answer is the same as after its sign-in page, and goes where nile keeps that one.
    /// </summary>
    public async Task<Pairing?> Pair(string store, CancellationToken ct)
    {
        if (store != "amazon") return null; var api = TestPage is { } t ? t + "/auth/" : "https://api.amazon.com/auth/"; var us = new { app_name = "AGSLauncher for Windows", app_version = "1.0.0", device_model = "Windows", device_name = (string?)null, device_serial = Guid.NewGuid().ToString("N").ToUpperInvariant(), device_type = "A2UMVHOX7UP4V7", domain = "Device", os_version = "10.0.19044.0" };
        async Task<(bool Ok, JsonElement J)> Post(string what, object with)
        {
            try { using var r = await Net.Http.PostAsync(api + what, new StringContent(JsonSerializer.Serialize(with), Encoding.UTF8, "application/json"), ct); return (r.IsSuccessStatusCode, JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement); }
            catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !ct.IsCancellationRequested) { throw new IOException("Amazon didn't answer. Try again in a moment.", e); }
        }
        await Fetch(For(store), ct); var (ok, c) = await Post("create/codepair", new { code_data = us }); if (!ok || S(c, "public_code") is not { } code || !Regex.IsMatch(code, "^[A-Z0-9]{4,10}$") || S(c, "private_code") is not { } key) throw new IOException("Amazon didn't answer. Try again in a moment.");
        var until = DateTime.Now.AddSeconds(Math.Clamp(N(c, "expires_in"), 30, 1800)); var every = TimeSpan.FromSeconds(TestPage is null ? Math.Clamp(N(c, "polling_interval_in_seconds"), 2, 30) : .3);
        return new("https://www.amazon.com/a/code?cbl-code=" + code, code, "amazon.com/code", async (_, stop) =>
        {
            while (true)
            {
                await Task.Delay(every, stop); if (DateTime.Now > until) throw new IOException("The code ran out. Try again.");
                var (yes, a) = await Post("register", new { auth_data = new { use_global_authentication = false, code_pair = new { public_code = code, private_code = key } }, registration_data = us, requested_extensions = new[] { "customer_info", "device_info" }, requested_token_type = new[] { "bearer", "mac_dms" }, user_context_map = new { } }); if (!yes) continue;
                var got = P(P(a, "response"), "success"); var who = P(P(got, "extensions"), "customer_info"); if (S(who, "user_id") is not { Length: > 0 } id || S(P(P(got, "tokens"), "bearer"), "refresh_token") is null) throw new IOException("The sign-in didn't work. Try again.");
                var all = got.EnumerateObject().ToDictionary(x => x.Name, x => (object)x.Value); all["NILE"] = new { token_obtain_time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 }; var at = Path.Combine(Home("amazon"), "nile"); Directory.CreateDirectory(at);
                File.WriteAllBytes(Path.Combine(at, Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(id))).ToLowerInvariant() + ".enc"), Lock(JsonSerializer.SerializeToUtf8Bytes(all), SHA256.HashData(Encoding.UTF8.GetBytes(id)))); File.WriteAllText(Path.Combine(at, "current_user.json"), JsonSerializer.Serialize(new { name = S(who, "given_name") ?? "", user_id = id }));
                Keep(ShelfPath(store), new Shelf()); Log.Info("signed in to amazon with a code"); await Sync(store, stop); return;
            }
        });
    }
    /// <summary>The form nile keeps its sign-in in: the starting block, locked by itself, and then the text.</summary>
    internal static byte[] Lock(byte[] text, byte[] key) { using var a = Aes.Create(); a.Key = key; a.GenerateIV(); return [.. a.EncryptEcb(a.IV, PaddingMode.None), .. a.EncryptCbc(text, a.IV)]; }
    /// <summary>Hands the code to the helper, which trades it for a sign-in it keeps in Summa's folder.</summary>
    public async Task Enter(Door d, string code, CancellationToken ct)
    {
        var a = await Run(d.Store, d.Store == "amazon" ? ["register", "--code=" + code, .. d.With] : ["auth", "--code=" + code], ct);
        var ok = d.Store switch { "epic" => File.Exists(Path.Combine(Home("epic"), "user.json")), "gog" => Json1(a.Out) is { } j && S(j, "access_token") != null, _ => Read(Path.Combine(Home("amazon"), "nile", "current_user.json")) is { } j && S(j, "user_id") != null };
        if (!ok) throw new IOException("The sign-in didn't work. Try again."); Keep(ShelfPath(d.Store), new Shelf()); Log.Info($"signed in to {d.Store}"); await Sync(d.Store, ct);
    }
    /// <summary>Forgets the account. Installed games stay.</summary>
    public async Task SignOut(string store)
    {
        For(store); lock (gate) if (queue.Any(w => w.Store == store)) throw new IOException("A game from there is still downloading. Cancel it first.");
        try { using var t = new CancellationTokenSource(20_000); if (store == "epic") await Run(store, ["auth", "--delete"], t.Token); else if (store == "amazon") await Run(store, ["auth", "--logout"], t.Token); } catch (Exception e) when (e is IOException or OperationCanceledException or Win32Exception) { Log.Warn($"signing out of {store}: {e.Message}"); }
        foreach (var f in new[] { ShelfPath(store), ShelfPath(store) + ".bak", store switch { "epic" => Path.Combine(Home(store), "user.json"), "gog" => Auth, _ => Path.Combine(Home(store), "nile", "current_user.json") } }) File.Delete(f);
        if (store == "amazon" && Path.Combine(Home(store), "nile") is var n && Directory.Exists(n)) foreach (var f in Directory.GetFiles(n, "*.enc")) File.Delete(f);
        await Look();
    }

    // ---------- what's on the account ----------
    public async Task Sync(string store, CancellationToken ct = default)
    {
        List<Game> l;
        if (store == "gog") l = await Gog(ct);
        else
        {
            var a = await Run(store, store == "epic" ? ["list", "--json", "--platform", "Windows"] : ["library", "sync"], ct); var j = store == "epic" ? Json1(a.Out) : Read(Path.Combine(Home("amazon"), "nile", "library.json"));
            if (j is not { ValueKind: JsonValueKind.Array } x || a.Code != 0) throw new IOException(Said(a)); l = store == "epic" ? Epic(x) : Amazon(x);
        }
        if (!SignedIn(store)) return; Keep(ShelfPath(store), new Shelf { At = DateTime.Now, Games = l }); Log.Info($"{store}: {l.Count} games on the account"); await Look();
    }
    /// <summary>Games the helper can install. Add-ons come with their game, and the Unreal engine and games other stores manage are left out.</summary>
    internal static List<Game> Epic(JsonElement list) => [.. list.EnumerateArray().Select(g =>
    {
        var m = P(g, "metadata"); var app = S(g, "app_name"); var name = S(g, "app_title"); if (app is null || name is null || P(m, "mainGameItem").ValueKind == JsonValueKind.Object && S(P(m, "mainGameItem"), "id") is { Length: > 0 }) return null;
        var own = P(m, "customAttributes"); if (S(P(own, "ThirdPartyManagedApp"), "value") is { Length: > 0 } || S(P(own, "ThirdPartyManagedProvider"), "value") is { Length: > 0 }) return null;
        if (L(m, "categories").Select(c => S(c, "path") ?? "").Any(c => c.StartsWith("addons") || c is "digitalextras" or "engines" or "software" or "plugins")) return null;
        string? Pic(params string[] types) => types.Select(t => L(m, "keyImages").Where(i => S(i, "type") == t).Select(i => S(i, "url")).FirstOrDefault()).FirstOrDefault(u => u?.StartsWith("https://") == true);
        return new Game { App = app, Name = name, Version = Built(P(P(g, "asset_infos"), "Windows")), Link = Uri.EscapeDataString($"{S(m, "namespace")}:{S(m, "id")}:{app}"), About = S(m, "description") is { Length: > 40 } d ? d : null, By = S(m, "developer") is { Length: > 0 } by ? by : null, Cover = Pic("DieselGameBoxTall", "OfferImageTall"), Hero = Pic("DieselGameBox", "OfferImageWide") };
    }).OfType<Game>().DistinctBy(g => g.App)];
    /// <summary>legendary prints this part the way Python shows an object.</summary>
    static string? Built(JsonElement a) => a.ValueKind == JsonValueKind.String ? Regex.Match(a.GetString()!, "build_version=(['\"])(.*?)\\1") is { Success: true } m ? m.Groups[2].Value : null : S(a, "build_version");
    internal static List<Game> Amazon(JsonElement list) => [.. list.EnumerateArray().Select(g => P(g, "product")).Where(p => S(p, "id") != null && S(p, "title") is { Length: > 0 }).Select(p =>
    {
        var d = P(P(p, "productDetail"), "details"); static string? Web(string? u) => u?.StartsWith("https://") == true ? u : null;
        return new Game { App = S(p, "id")!, Name = S(p, "title")!, About = S(d, "shortDescription"), By = S(d, "developer"), Hero = Web(S(d, "backgroundUrl1")) ?? Web(S(d, "backgroundUrl2")) };
    }).DistinctBy(g => g.App)];
    async Task<List<Game>> Gog(CancellationToken ct)
    {
        var a = await Run("gog", ["auth"], ct); var key = Json1(a.Out) is { } j ? S(j, "access_token") : null; if (key is null) throw new IOException("The store wants you to sign in again. Do that in Settings, Stores.");
        var l = new List<Game>();
        for (int page = 1, pages = 1; page <= pages && page < 400; page++)
        {
            using var q = new HttpRequestMessage(HttpMethod.Get, $"{(TestPage is { } t ? t : "https://embed.gog.com")}/account/getFilteredProducts?mediaType=1&page={page}"); q.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            try { using var r = await Net.Http.SendAsync(q, ct); r.EnsureSuccessStatusCode(); using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)); pages = (int)N(d.RootElement, "totalPages"); l.AddRange(GogPage(d.RootElement)); }
            catch (Exception e) when (e is HttpRequestException or JsonException) { throw new IOException("GOG didn't answer. Try again in a moment.", e); }
        }
        return [.. l.DistinctBy(g => g.App)];
    }
    internal static IEnumerable<Game> GogPage(JsonElement page) => L(page, "products").Where(p => P(p, "isGame").ValueKind != JsonValueKind.False && P(P(p, "worksOn"), "Windows").ValueKind != JsonValueKind.False && S(p, "id") != null && S(p, "title") is { Length: > 0 }).Select(p => new Game { App = S(p, "id")!, Name = S(p, "title")! }).ToList();
    /// <summary>Once in a while: what was bought elsewhere, and newer versions of what's installed.</summary>
    public async Task Daily()
    {
        foreach (var h in Helpers)
            try { if (gone.IsCancellationRequested || Playing() || On(h.Store) is not { } s) continue; if (DateTime.Now - s.At > TimeSpan.FromHours(20)) { await Sync(h.Store, gone.Token); if (settings.DirectUpdates) await Updates(h.Store); } }
            catch (Exception e) when (e is IOException or OperationCanceledException or Win32Exception) { Log.Warn($"{h.Store}: {e.Message}"); }
        Pump();
    }
    async Task Updates(string store)
    {
        var here = Have().Where(g => g.Store == store && Directory.Exists(g.Dir)).ToList(); if (here.Count == 0) return; HashSet<string> old = [];
        if (store == "epic") { var now = On(store)!.Games.ToDictionary(g => g.App, g => g.Version); old = [.. here.Where(g => now.GetValueOrDefault(g.App) is { } v && v != g.Version).Select(g => g.App)]; }
        else if (store == "gog") { foreach (var g in here) if (Json1((await Run(store, ["info", g.App, "--os", "windows"], gone.Token)).Out) is { } j && S(j, "buildId") is { } v && v != g.Version) old.Add(g.App); }
        else if (Json1((await Run(store, ["list-updates", "--json"], gone.Token)).Out) is { ValueKind: JsonValueKind.Array } j) old = [.. j.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)];
        foreach (var g in here.Where(g => old.Contains(g.App))) { Log.Info($"update: {g.Name}"); Add(new() { Store = store, App = g.App, Name = g.Name, Dir = g.Dir, Update = true }); }
    }

    // ---------- choosing ----------
    /// <summary>The account's own record of an entry. The same game can have a different number in the store's app, so the name counts too.</summary>
    static Game? Match(Entry e) => Covers(e.Source) && On(e.Source) is { } s ? s.Games.FirstOrDefault(g => IdOf(e.Source, g.App) == e.Id) ?? s.Games.FirstOrDefault(g => Titles.Key(g.Name) == Titles.Key(e.Name)) : null;
    public string Folder() => settings.GamesFolder is { Length: > 0 } f ? f : Paths.Testing ? Path.Combine(Paths.Data, "Games") : Path.Combine(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).OrderByDescending(d => d.AvailableFreeSpace).Select(d => d.RootDirectory.FullName).FirstOrDefault() ?? @"C:\", "Summa Games") is var to && Directory.Exists(to[..^"Summa Games".Length] + "Universal Games") ? to[..^"Summa Games".Length] + "Universal Games" : to;
    public object Can(Entry e) => new { covers = Covers(e.Source), on = SignedIn(e.Source), can = Match(e) != null, app = !Covers(e.Source) || Clients.Here(e.Source), to = Folder(), by = Covers(e.Source) ? For(e.Source).Name : null, repo = Match(e) is { } g ? Repo(e.Source, g.App) : null };
    static long Free(string dir) { try { return new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace; } catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return 0; } }
    string Tongue => settings.Language is { Length: > 0 } l && l != "auto" ? l : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    internal static string GogTongue(string two, IEnumerable<string> has) { var l = has.ToList(); return l.FirstOrDefault(x => x.Equals(CultureInfo.CurrentUICulture.Name, StringComparison.OrdinalIgnoreCase) && x.StartsWith(two)) ?? l.FirstOrDefault(x => x.StartsWith(two, StringComparison.OrdinalIgnoreCase)) ?? "en-US"; }
    /// <summary>How much there is to download and how much room it takes.</summary>
    public async Task<object> Size(Entry e, string to) { var g = Match(e) ?? throw new IOException("That game isn't on the account you signed in with."); var (down, disk, _, _) = await Ask(e.Source, g.App, gone.Token); return new { down, disk, free = Free(to) }; }
    async Task<(long Down, long Disk, string? Folder, string Tongue)> Ask(string store, string app, CancellationToken ct)
    {
        var a = await Run(store, store switch { "epic" => ["info", app, "--json", "--platform", "Windows"], "gog" => ["info", app, "--os", "windows", "--with-dlcs"], _ => ["install", app, "--info", "--json"] }, ct);
        if (Json1(a.Out) is not { ValueKind: JsonValueKind.Object } j) throw new IOException(Said(a));
        if (store == "epic") { var m = P(j, "manifest"); return m.ValueKind != JsonValueKind.Object ? throw new IOException(Said(a)) : (N(m, "download_size"), N(m, "disk_size"), null, "en"); }
        if (store == "gog") { var lang = GogTongue(Tongue, L(j, "languages").Select(x => x.GetString()).OfType<string>()); var (d, k) = GogSize(j, lang); return (d, k, S(j, "folder_name"), lang); }
        var all = N(j, "download_size"); return (all, all, null, "en");
    }
    internal static (long Down, long Disk) GogSize(JsonElement j, string lang) { var s = P(j, "size"); long Sum(string k) => N(P(s, "*"), k) + N(P(s, lang), k) + L(j, "dlcs").Sum(d => N(P(P(d, "size"), "*"), k) + N(P(P(d, "size"), lang), k)); return (Sum("download_size"), Sum("disk_size")); }
    /// <summary>A name Windows takes as a folder.</summary>
    internal static string Plain(string name) { var s = Regex.Replace(string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '™' or '®' or '©' or '%' ? ' ' : c)), @"\s+", " ").Trim(' ', '.'); return s.Length == 0 || Regex.IsMatch(s, @"^(con|prn|aux|nul|com\d|lpt\d)$", RegexOptions.IgnoreCase) ? "Game " + s : s.Length > 80 ? s[..80].Trim(' ', '.') : s; }

    // ---------- downloading ----------
    public void Get(Entry e, string to)
    {
        var g = Match(e) ?? throw new IOException("That game isn't on the account you signed in with."); if (Path.GetPathRoot(to) is not { Length: > 1 }) throw new IOException("Choose a folder to install to."); Want? had; lock (gate) had = queue.FirstOrDefault(w => w.Store == e.Source && w.App == g.App); if (had != null) { if (had.Paused) Resume(Repo(had.Store, had.App)); return; }
        // GOG's helper names the folder itself. It's filled in once the helper says what it will be.
        Add(new() { Store = e.Source, App = g.App, Name = e.Name, Dir = Path.Combine(to, Plain(g.Name)) });
    }
    void Add(Want w) { lock (gate) { if (queue.Any(x => x.Store == w.Store && x.App == w.App)) return; queue.Add(w); } KeepQueue(); Show(w, "queued"); Pump(); }
    Job Show(Want w, string stage, long done = -1, long total = -1, string? error = null, string? entry = null)
    {
        Job j; var k = Repo(w.Store, w.App);
        // A new one each time it ends, so that a second try can be told from the first.
        lock (gate) { if (!jobs.TryGetValue(k, out j!) || j.Error != null || j.Stage == "done") j = jobs[k] = JobOf(w, stage); j.Stage = stage; if (done >= 0) (j.Done, j.Total) = (done, total); j.Error = error; j.EntryId = entry; if (error != null || stage == "done") jobs.Remove(k); }
        Changed?.Invoke(j); return j;
    }
    Want Waiting(string repo) { lock (gate) return queue.FirstOrDefault(w => Repo(w.Store, w.App) == repo) ?? throw new IOException("That download is already over."); }
    public void Pause(string repo) { var w = Waiting(repo); w.Paused = true; KeepQueue(); Halt(repo); Show(w, "paused"); }
    public void Resume(string repo) { var w = Waiting(repo); w.Paused = false; KeepQueue(); Show(w, "queued"); Pump(); }
    void Halt(string repo) { lock (gate) if (running.TryGetValue(repo, out var c)) c.Cancel(); }
    /// <summary>Calls it off. What's there of a new game goes, and a game that was being updated stays.</summary>
    public async Task Cancel(string repo)
    {
        var w = Waiting(repo); lock (gate) queue.Remove(w); KeepQueue(); Halt(repo); Show(w, "paused", error: "Cancelled");
        for (var i = 0; i < 100; i++) { lock (gate) if (!running.ContainsKey(repo)) break; await Task.Delay(100); }
        if (!w.Update && w.Made) await Task.Run(() => Clear(w.Dir)); await Forget(w.Store, w.App, w.Update);
    }
    static void Clear(string dir) { try { if (Mine(dir) && Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"clearing {dir}: {e.Message}"); } }
    /// <summary>A whole drive, or a folder with Windows, the player's own files or other programs in it, is never Summa's to remove.</summary>
    internal static bool Mine(string dir) => Path.IsPathFullyQualified(dir) && Path.GetPathRoot(dir) is { Length: > 1 } root && !Util.Norm(dir).Equals(Util.Norm(root), StringComparison.OrdinalIgnoreCase)
        && !new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData }.Select(Environment.GetFolderPath).Any(f => f.Length > 0 && Util.Under(f, Util.Norm(dir)));

    public void Pump() { if (Interlocked.Exchange(ref pumping, 1) == 0) _ = Task.Run(Work); }
    async Task Work()
    {
        try
        {
            while (!gone.IsCancellationRequested)
            {
                Want? w; lock (gate) w = queue.FirstOrDefault(q => !q.Paused); if (w is null) return;
                // A game that's running needs the PC and the connection more.
                if (Playing()) { if (Jobs.FirstOrDefault(j => j.Repo == Repo(w.Store, w.App))?.Stage != "paused") Show(w, "paused"); await Task.Delay(Pretend is null ? 5000 : 500, gone.Token); continue; }
                await One(w);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("direct installs", e); }
        finally { Volatile.Write(ref pumping, 0); bool more; lock (gate) more = queue.Any(q => !q.Paused); if (more && !gone.IsCancellationRequested) _ = Task.Delay(1000).ContinueWith(_ => Pump()); }
    }
    async Task One(Want w)
    {
        var repo = Repo(w.Store, w.App); using var stop = CancellationTokenSource.CreateLinkedTokenSource(gone.Token); lock (gate) { if (!queue.Contains(w) || w.Paused) return; running[repo] = stop; }
        using var watch = new Timer(_ => { if (Playing()) try { stop.Cancel(); } catch (ObjectDisposedException) { } }, null, 2000, 2000);
        try
        {
            Show(w, "looking"); var got = await Install(w, stop.Token); KeepGot(l => l.Where(g => g.Store != w.Store || g.App != w.App).Append(got)); lock (gate) queue.Remove(w); KeepQueue();
            Log.Info($"{(w.Update ? "updated" : "installed")} {w.Name} {got.Version} from {w.Store}"); try { await Look(); } catch (Exception e) { Log.Error("library after an install", e); }
            Show(w, "done", entry: w.Update ? null : IdOf(w.Store, w.App));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { lock (gate) if (!queue.Contains(w)) return; if (!gone.IsCancellationRequested) Show(w, "paused"); }
        catch (Exception e)
        {
            if (e is IOException) Log.Warn($"{w.Name}: {e.Message}"); else Log.Error("installing " + w.Name, e);
            // What did arrive stays, so a second try goes on from there. An update that failed isn't worth a message: the game still works, and it's tried again another day.
            var again = w.Made && !w.Update; lock (gate) { if (again) w.Paused = true; else queue.Remove(w); } KeepQueue();
            Show(w, "paused", error: w.Update ? "Cancelled" : e is IOException ? e.Message : "The store's servers didn't deliver it. Try again, or install it with the store's own app."); if (again) Show(w, "paused");
        }
        finally { lock (gate) running.Remove(repo); }
    }
    static string Parts(Want w) => Path.Combine(w.Dir, ".universal");
    async Task<Got> Install(Want w, CancellationToken ct)
    {
        var (down, disk, folder, lang) = await Ask(w.Store, w.App, ct);
        if (!w.Update)
        {
            if (!w.Made)
            {
                if (folder != null) { if (Plain(folder) != folder) folder = null; else w.Dir = Path.Combine(Path.GetDirectoryName(w.Dir)!, folder); if (folder is null) throw new IOException("The store's servers didn't deliver it. Try again, or install it with the store's own app."); }
                // The note says an earlier try left this here. Anything else in the way belongs to someone else.
                if (Directory.Exists(w.Dir) && !File.Exists(Parts(w)) && Directory.EnumerateFileSystemEntries(w.Dir).Any()) throw new IOException($"There's already a folder called {Path.GetFileName(w.Dir)} there. Choose another place.");
                try { Directory.CreateDirectory(w.Dir); File.WriteAllText(Parts(w), Key(w.Store, w.App)); } catch (UnauthorizedAccessException) { throw new IOException("Summa isn't allowed to write to that folder. Choose another one."); }
                w.Made = true; KeepQueue();
            }
            if (Free(w.Dir) + Used(w.Dir) < disk) throw new IOException("There isn't enough free space for it there.");
        }
        Show(w, "downloading", 0, down); long told = 0; long size = down;
        void Line(string l)
        {
            if (Regex.Match(l, @"Download size: ([\d.]+) MiB") is { Success: true } m) size = (long)(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 1048576);
            if (Progress(l, size) is not { } at || ct.IsCancellationRequested || Environment.TickCount64 - told < 400) return; told = Environment.TickCount64; lock (gate) if (w.Paused || !queue.Contains(w)) return;
            Show(w, at.Total > 0 && at.Done >= at.Total ? "installing" : "downloading", at.Done, at.Total);
        }
        string support = Path.Combine(Home("gog"), "support", w.App), up = Path.GetDirectoryName(w.Dir)!;
        string[] args = w.Store switch
        {
            "epic" => w.Update ? ["-y", "install", w.App, "--update-only", "--skip-sdl"] : ["-y", "install", w.App, "--base-path", up, "--game-folder", Path.GetFileName(w.Dir), "--platform", "Windows", "--skip-sdl"],
            "gog" => [w.Update ? "update" : "download", w.App, "--platform", "windows", "--path", w.Update ? w.Dir : up, "--support", support, "--with-dlcs", "--lang", lang],
            _ => w.Update ? ["update", w.App] : ["install", w.App, "--path", w.Dir],
        };
        var a = await Run(w.Store, args, ct, Line);
        if (w.Store == "amazon" && a.Trouble.Any(t => t.StartsWith("Checksum"))) a = await Run(w.Store, ["verify", w.App], ct, Line);
        Show(w, "installing"); Got? got = w.Store switch { "epic" => EpicGot(w), "gog" => a.Code == 0 ? await GogGot(w, support, ct) : null, _ => a.Trouble.Count == 0 ? AmazonGot(w) : null };
        if (got is null || w.Store == "epic" && a.Code != 0 && !w.Update) throw new IOException(Said(a)); File.Delete(Parts(w)); got.Size = got.Size > 0 ? got.Size : disk; return got;
    }
    static long Used(string dir) { try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; } }
    /// <summary>How far along, from a line the helper prints each second. Epic's counts pieces, so the size comes from the line before.</summary>
    internal static (long Done, long Total)? Progress(string line, long size)
    {
        if (Regex.Match(line, @"= Progress: ([\d.]+)(%?) \(?(\d+)/(\d+)") is not { Success: true } m || !double.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var part)) return null;
        if (m.Groups[2].Length > 0) return ((long)(size * Math.Clamp(part / 100, 0, 1)), size); return long.TryParse(m.Groups[3].Value, out var d) && long.TryParse(m.Groups[4].Value, out var t) ? (Math.Min(d, t), t) : null;
    }

    // ---------- what arrived ----------
    static Got? EpicGot(Want w)
    {
        if (Read(Path.Combine(Home("epic"), "installed.json")) is not { } all || P(all, w.App) is not { ValueKind: JsonValueKind.Object } g || S(g, "install_path") is not { } dir || !Directory.Exists(dir)) return null;
        var got = new Got { Store = "epic", App = w.App, Name = w.Name, Dir = Util.Norm(dir), Version = S(g, "version") ?? "", Size = N(g, "install_size") }; var p = P(g, "prereq_info");
        if (S(p, "path") is { Length: > 0 } exe && Inside(got.Dir, exe) is { } f) got.Steps.Add(new("epic:" + string.Join(",", L(p, "ids").Select(x => x.ToString())), f, S(p, "args") ?? "")); return got;
    }
    static Got? AmazonGot(Want w) => Read(Path.Combine(Home("amazon"), "nile", "installed.json")) is { ValueKind: JsonValueKind.Array } all && all.EnumerateArray().FirstOrDefault(x => S(x, "id") == w.App) is { ValueKind: JsonValueKind.Object } g && S(g, "path") is { } dir && File.Exists(Path.Combine(dir, "fuel.json")) ? new() { Store = "amazon", App = w.App, Name = w.Name, Dir = Util.Norm(dir), Version = S(g, "version") ?? "", Size = N(g, "size") } : null;
    /// <summary>A path the game's own files name, if it stays inside the game's folder.</summary>
    internal static string? Inside(string dir, string path) { var f = Util.Norm(Path.Combine(dir, path.Replace('/', '\\').TrimStart('\\'))); return Util.Under(f, dir) ? f : null; }
    async Task<Got?> GogGot(Want w, string support, CancellationToken ct)
    {
        var got = new Got { Store = "gog", App = w.App, Name = w.Name, Dir = w.Dir }; if (Read(Path.Combine(w.Dir, $"goggame-{w.App}.info")) is { } info && GogStart(info, w.Dir) is var (exe, args, cwd)) (got.Exe, got.Args, got.Cwd) = (exe, args, cwd);
        if (Read(Path.Combine(Home("gog"), "heroic_gogdl", "manifests", w.App)) is not { } m) return got.Exe is null ? null : got;
        var now = Json1((await Run("gog", ["info", w.App, "--os", "windows"], ct)).Out); got.Version = now is { } n ? S(n, "buildId") ?? "" : ""; var called = now is { } o ? S(o, "versionName") ?? "" : ""; var needs = GogNeeds(m);
        if (needs.Count > 0)
        {
            // The helper removes runtimes that aren't asked for again, so the ones other games use are named too.
            var at = Path.Combine(Home("gog"), "redist"); Directory.CreateDirectory(at); var list = Path.Combine(at, ".gogdl-redist-manifest"); var had = Read(list) is { } r ? L(r, "HGLInstalled").Select(x => x.GetString()).OfType<string>() : [];
            await Run("gog", ["redist", "--ids", string.Join(',', needs.Concat(had).Distinct()), "--path", at], ct); if (Read(list) is { } made) got.Steps = GogSteps(m, made, got, called, at, support, Tongue);
        }
        else got.Steps = GogSteps(m, default, got, called, "", support, Tongue);
        return got;
    }
    internal static (string Exe, string? Args, string? Cwd)? GogStart(JsonElement info, string dir)
    {
        var tasks = L(info, "playTasks").Where(t => S(t, "type") is "FileTask" or null && S(t, "path") is { Length: > 0 }).ToList(); if (tasks.Count == 0) return null;
        var t = tasks.FirstOrDefault(x => P(x, "isPrimary").ValueKind == JsonValueKind.True) is { ValueKind: JsonValueKind.Object } first ? first : tasks[0]; if (Inside(dir, S(t, "path")!) is not { } exe) return null;
        return (exe, S(t, "arguments"), S(t, "workingDir") is { Length: > 0 } c ? Inside(dir, c) : Path.GetDirectoryName(exe));
    }
    static bool V1(JsonElement m) => N(m, "version") == 1;
    /// <summary>The runtimes a game asks for, by GOG's names, and GOG's own setup program when it needs that.</summary>
    internal static List<string> GogNeeds(JsonElement m) => [.. (V1(m) ? L(P(m, "product"), "depots").Select(d => S(d, "redist")) : L(m, "dependencies").Select(x => x.GetString())).Append(P(m, "scriptInterpreter").ValueKind == JsonValueKind.True ? "ISI" : null).OfType<string>().Where(x => Regex.IsMatch(x, @"^\w+$")).Distinct()];
    static readonly Dictionary<string, string> Spoken = new() { ["en"] = "English", ["es"] = "Spanish", ["de"] = "German", ["fr"] = "French", ["pt"] = "Portuguese", ["it"] = "Italian", ["pl"] = "Polish", ["ru"] = "Russian", ["zh"] = "Chinese" };
    /// <summary>What GOG's own app would run after a download, with the same options: the game's settings first, then the runtimes.</summary>
    internal static List<Step> GogSteps(JsonElement m, JsonElement redist, Got g, string called, string runtimes, string support, string tongue)
    {
        var l = new List<Step>(); var say = Spoken.GetValueOrDefault(tongue, "English"); string Options(string product, string language) => $"/VERYSILENT \"/DIR={g.Dir}\" /Language={language} /LANG={language} /ProductId={product} /galaxyclient /buildId={Safe(g.Version)} /versionName={Safe(called)} \"/supportDir={support}\" /nodesktopshorctut /nodesktopshortcut";
        static string Safe(string s) => Regex.Replace(s, @"[^\w.-]", ""); void Own(string? exe, string product, string language) { if (exe != null && File.Exists(exe)) l.Add(new(null, exe, Options(Safe(product), language))); }
        if (V1(m)) { foreach (var c in L(P(m, "product"), "support_commands")) if (S(c, "executable") is { Length: > 0 } e && L(c, "languages").Select(x => x.GetString()).Any(x => x == "Neutral" || x?.Equals(say, StringComparison.OrdinalIgnoreCase) == true)) Own(Inside(support, Path.Combine(S(c, "gameID") ?? "", e.TrimStart('\\', '/'))), S(c, "gameID") ?? g.App, say.ToLowerInvariant()); }
        else foreach (var p in L(m, "products").Where(p => S(p, "productId") is { } id && (id == g.App || File.Exists(Path.Combine(g.Dir, $"goggame-{id}.info")))))
            { var id = S(p, "productId")!; if (P(m, "scriptInterpreter").ValueKind == JsonValueKind.True) Own(Inside(runtimes.Length > 0 ? runtimes : support, @"__redist\ISI\scriptinterpreter.exe"), id, say); else if (S(p, "temp_executable") is { Length: > 0 } e) Own(Inside(support, Path.Combine(id, e.TrimStart('\\', '/'))), id, say.ToLowerInvariant()); }
        var want = GogNeeds(m); foreach (var d in L(redist, "depots"))
            if (S(d, "dependencyId") is { } id && id != "ISI" && want.Contains(id) && S(P(d, "executable"), "path") is { Length: > 0 } e && e.StartsWith("__redist") && Inside(runtimes, e) is { } f && File.Exists(f))
                l.Add(f.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? new("gog:" + id, "msiexec", $"/i \"{f}\" /qb") : new("gog:" + id, f, S(P(d, "executable"), "arguments") ?? ""));
        return l;
    }

    // ---------- starting ----------
    public Action<string>? Say;
    internal sealed record Plan(string Exe, string Args, string? Cwd, Dictionary<string, string> Env);
    /// <summary>What to run. Epic and Amazon games want to hear from their helper who is playing, which takes a few seconds.</summary>
    public Plan Start(Entry e)
    {
        var g = Find(e.Id) ?? throw new LaunchException("Summa didn't install this one. Look for it again in Settings, Library."); lock (gate) if (queue.Any(w => w.Store == g.Store && w.App == g.App && running.ContainsKey(Repo(g.Store, g.App)))) throw new LaunchException("It's being updated. Try again when that's done.");
        First(g); if (g.Store == "gog") return g.Exe is { } x && File.Exists(x) ? new(x, g.Args ?? "", g.Cwd, []) : throw new LaunchException("Summa couldn't find the program that starts this game.");
        using var t = new CancellationTokenSource(TimeSpan.FromSeconds(60)); Answer? a = null;
        try
        {
            a = Task.Run(() => Run(g.Store, g.Store == "epic" ? ["launch", g.App, "--json", "--skip-version-check", "--language", Tongue] : ["launch", g.App, "--json"], t.Token)).GetAwaiter().GetResult(); var p = Read(g.Store, a.Out, g.Dir);
            // No internet, or the sign-in ran out. Many games still start.
            if (p is null && g.Store == "epic") { a = Task.Run(() => Run(g.Store, ["launch", g.App, "--json", "--offline", "--language", Tongue], t.Token)).GetAwaiter().GetResult(); p = Read(g.Store, a.Out, g.Dir); }
            if (p != null && File.Exists(p.Exe)) return p;
        }
        catch (Exception x) when (x is OperationCanceledException or IOException or Win32Exception) { Log.Warn($"starting {g.Name}: {x.Message}"); }
        throw new LaunchException(a != null && Said(a).Contains("sign in") ? Said(a) : "The store didn't answer, so the game can't start right now. Check the internet connection and try again.");
    }
    internal static Plan? Read(string store, string text, string dir)
    {
        if (Json1(text) is not { ValueKind: JsonValueKind.Object } j) return null; static IEnumerable<string> Words(JsonElement e, string k) => L(e, k).Select(x => x.ToString()); static Dictionary<string, string> Env(JsonElement e) => e.ValueKind == JsonValueKind.Object ? e.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.ToString()) : [];
        if (store == "amazon") { var c = P(j, "command"); return S(c, "instruction") is { } f && Inside(dir, Path.GetRelativePath(dir, f)) is { } exe ? new(exe, Join(Words(c, "arguments")), Beside(dir), Env(P(j, "env"))) : null; }
        return S(j, "game_executable") is { Length: > 0 } e && Inside(dir, e) is { } at ? new(at, Join(Words(j, "game_parameters").Concat(Words(j, "user_parameters")).Concat(Words(j, "egl_parameters"))), S(j, "working_directory"), Env(P(j, "environment"))) : null;
        static string Beside(string dir) { try { using var d = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "fuel.json")), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); return S(P(d.RootElement, "Main"), "WorkingSubdirOverride") is { Length: > 0 } s ? Inside(dir, s) ?? dir : dir; } catch (Exception x) when (x is IOException or JsonException) { return dir; } }
    }
    /// <summary>One command line from separate words, by Windows' own rules for quotes.</summary>
    internal static string Join(IEnumerable<string> words) => string.Join(' ', words.Select(w => w.Length > 0 && !w.Any(c => char.IsWhiteSpace(c) || c == '"') ? w : "\"" + Regex.Replace(Regex.Replace(w, @"(\\*)""", "$1$1\\\""), @"(\\+)$", "$1$1") + "\""));
    /// <summary>Runs what the game needs once, in one go, so Windows asks for permission a single time. Saying no doesn't stop the game.</summary>
    void First(Got g)
    {
        if (g.Steps.Count == 0) return; HashSet<string> done; lock (files) done = Json.Load<HashSet<string>>(DonePath) ?? []; var todo = g.Steps.Where(s => s.Key is null || !done.Contains(s.Key)).Where(s => s.Exe == "msiexec" || File.Exists(s.Exe)).ToList();
        if (todo.Count > 0)
        {
            if (todo.Any(s => (s.Exe + s.Args).AsSpan().IndexOfAny('%', '\n', '\r') >= 0 || Regex.Replace(s.Args, "\"[^\"]*\"", "").AsSpan().IndexOfAny("&|<>^") >= 0)) { Log.Warn($"{g.Name}: its setup was left out"); return; }
            Say?.Invoke("Setting it up for the first time"); var line = string.Join(" & ", todo.Select(s => $"\"{s.Exe}\" {s.Args}")); Log.Info($"first start of {g.Name}: {string.Join(", ", todo.Select(s => Path.GetFileName(s.Exe)))}");
            if (!Paths.Testing)
                try { using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{line}\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }); p?.WaitForExit(600_000); }
                catch (Win32Exception e) { Log.Warn($"{g.Name}: its setup didn't run: {e.Message}"); return; }
            foreach (var s in todo) if (s.Key != null) done.Add(s.Key); Keep(DonePath, done);
        }
        KeepGot(l => l.Select(x => { if (x.Store == g.Store && x.App == g.App) x.Steps = []; return x; }));
    }

    // ---------- removing ----------
    public async Task Uninstall(Entry e)
    {
        var g = Find(e.Id) ?? throw new IOException("Summa didn't install this one."); lock (gate) if (queue.Any(w => w.Store == g.Store && w.App == g.App)) throw new IOException("It's being updated. Try again when that's done.");
        if (!Mine(g.Dir)) throw new IOException("Summa won't remove that folder. Delete it yourself in Files.");
        if (Directory.Exists(g.Dir)) { await Task.Run(() => Files.FileService.Recycle([g.Dir])); if (Directory.Exists(g.Dir)) throw new IOException("Some of its files are in use. Close the game and try again."); }
        KeepGot(l => l.Where(x => x.Store != g.Store || x.App != g.App)); await Forget(g.Store, g.App, false); Log.Info($"uninstalled {g.Name}"); await Look();
    }
    /// <summary>The helpers keep their own lists. A game that's gone has to leave those too, or the next install would think it's there.</summary>
    async Task Forget(string store, string app, bool stays)
    {
        if (stays) return;
        try
        {
            if (store == "epic") { if (Read(Path.Combine(Home(store), "installed.json")) is { } all && P(all, app).ValueKind == JsonValueKind.Object) { using var t = new CancellationTokenSource(60_000); await Run(store, ["-y", "uninstall", app, "--keep-files", "--skip-uninstaller"], t.Token); } foreach (var f in Directory.Exists(Path.Combine(Home(store), "tmp")) ? Directory.GetFiles(Path.Combine(Home(store), "tmp"), app + ".*") : []) File.Delete(f); }
            else if (store == "gog") { File.Delete(Path.Combine(Home(store), "heroic_gogdl", "manifests", app)); var s = Path.Combine(Home(store), "support", app); if (Directory.Exists(s)) Directory.Delete(s, true); }
            else { var f = Path.Combine(Home(store), "nile", "installed.json"); if (Read(f) is { ValueKind: JsonValueKind.Array } all) File.WriteAllText(f, JsonSerializer.Serialize(all.EnumerateArray().Where(x => S(x, "id") != app))); File.Delete(Path.Combine(Home(store), "nile", "manifests", app + ".raw")); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or Win32Exception) { Log.Warn($"forgetting {app}: {e.Message}"); }
    }
}
