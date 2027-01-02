using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Summa.Core;
using Summa.Library;
using global::Windows.ApplicationModel.Store.Preview.InstallControl;

namespace Summa.Store;

/// <summary>
/// Microsoft Store and Xbox games, through the part of Windows that the store uses itself. It works with the account Windows is signed in
/// to, so there's nothing to sign in to here. It only installs what that account may play: nothing is ever bought.
/// </summary>
internal sealed class XboxInstalls : IDisposable
{
    readonly Dictionary<string, Job> jobs = []; readonly Dictionary<string, (string Name, bool Game)> known = []; readonly Dictionary<string, long> asked = []; Timer? timer; volatile bool gone; int busy;
    public Func<Task> Look = () => Task.CompletedTask; public Func<string, string?> EntryOf = _ => null; public Func<bool> Playing = () => false;
    public event Action<Job>? Changed;
    public List<Job> Now { get { lock (jobs) return [.. jobs.Values]; } }
    /// <summary>Windows' own list isn't touched while testing.</summary>
    public void Start() { if (!Paths.Testing) timer ??= new(_ => Tick(), null, 4000, Timeout.Infinite); }
    public void Dispose() { gone = true; timer?.Dispose(); }
    static string Key(string product) => "xbox:" + product;
    internal static bool Good(string product) => product.Length is >= 10 and <= 14 && product.All(char.IsAsciiLetterOrDigit);

    public async Task Get(string product, string name, bool free)
    {
        if (!Good(product)) throw new IOException("Summa doesn't know where to install this from."); if (Paths.Testing) { Log.Info($"test: would install '{name}'"); throw new IOException("Blocked while testing."); }
        lock (jobs) { asked[product] = Environment.TickCount64; known[product] = (name, true); } Show(product, name, "looking", 0, 0);
        try
        {
            var m = new AppInstallManager();
            // A free game has to be added to the account first, like its Get button does.
            if (free) { var g = await m.GetFreeUserEntitlementAsync(product, "", ""); Log.Info($"{name}: free licence {g.Status}"); }
            var l = await m.StartProductInstallAsync(product, "", "", "Summa", false, false, "", null); Log.Info($"windows took '{name}': {l.Count} packages"); if (l.Count == 0) throw new IOException(No); timer?.Change(500, Timeout.Infinite);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or IOException) { Log.Warn($"{name}: 0x{e.HResult:X8} {e.Message}"); lock (jobs) { asked.Remove(product); jobs.Remove(product); } Changed?.Invoke(new() { Repo = Key(product), Name = name, Stage = "paused", Error = "Cancelled" }); throw new IOException(No, e); }
    }
    const string No = "Windows didn't install it. You need Game Pass for it, or to own it on the account the Microsoft Store uses.";
    void Show(string product, string name, string stage, long done, long total) { Job j; lock (jobs) { if (jobs.TryGetValue(product, out j!) && (j.Stage, j.Done, j.Total) == (stage, done, total)) return; j = jobs[product] = new() { Repo = Key(product), Name = name, Stage = stage, Done = done, Total = total }; } Changed?.Invoke(j); }

    internal static string Stage(AppInstallState s) => s switch
    {
        AppInstallState.Pending or AppInstallState.ReadyToDownload => "queued", AppInstallState.Starting or AppInstallState.AcquiringLicense => "looking", AppInstallState.Downloading => "downloading", AppInstallState.RestoringData or AppInstallState.Installing => "installing",
        AppInstallState.Completed => "done", AppInstallState.Canceled => "gone", AppInstallState.Error => "error", _ => "paused",
    };
    void Tick()
    {
        if (gone || Interlocked.Exchange(ref busy, 1) != 0) return; var moving = false;
        try
        {
            var seen = new HashSet<string>();
            foreach (var i in new AppInstallManager().AppInstallItems)
            {
                if (i.InstallType != AppInstallType.Install || i.ProductId is not { Length: > 0 } p || Name(p) is not { Game: true } n) continue; var s = i.GetCurrentStatus(); var at = Stage(s.InstallState); seen.Add(p);
                if (at == "error") { Over(p, n.Name, $"0x{s.ErrorCode?.HResult:X8}", i.PackageFamilyName); continue; } if (at is "gone" or "done") { Over(p, n.Name, at, i.PackageFamilyName); continue; }
                moving = true; var total = (long)s.DownloadSizeInBytes; if (total < 2) total = 0; Show(p, n.Name, at, total > 0 ? Math.Min((long)s.BytesDownloaded, total) : 0, total);
            }
            // Finished ones leave the list by themselves. Whether it worked shows in what's installed.
            List<Job> left; lock (jobs) left = [.. jobs.Where(j => !seen.Contains(j.Key) && (j.Value.Stage != "looking" || Environment.TickCount64 - asked.GetValueOrDefault(j.Key) > 60_000)).Select(j => j.Value)]; foreach (var j in left) Over(j.Repo[5..], j.Name, "done", null);
            lock (jobs) moving |= jobs.Count > 0;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException) { Log.Warn("windows' install list: " + e.Message); }
        catch (Exception e) { Log.Error("windows' install list", e); }
        finally { Volatile.Write(ref busy, 0); if (!gone) try { timer?.Change(moving ? 2000 : Playing() ? 60_000 : 12_000, Timeout.Infinite); } catch (ObjectDisposedException) { } }
    }
    void Over(string product, string name, string how, string? family)
    {
        bool mine; lock (jobs) { if (!jobs.Remove(product)) return; mine = asked.Remove(product); } var j = new Job { Repo = Key(product), Name = name, Stage = "done" };
        if (how == "gone") j.Error = "Cancelled"; else if (how != "done") { Log.Warn($"{name}: {how}"); j.Stage = "paused"; j.Error = mine ? No : "Cancelled"; }
        if (j.Error != null) { Changed?.Invoke(j); return; }
        _ = Task.Run(async () => { try { family ??= (await Ask([product])).Select(x => S(P(x, "Properties"), "PackageFamilyName")).FirstOrDefault(); await Look(); } catch (Exception e) { Log.Warn($"{name}: {e.Message}"); } j.EntryId = family is null ? null : EntryOf(family); Changed?.Invoke(j); });
    }
    AppInstallItem Item(string product) => new AppInstallManager().AppInstallItems.FirstOrDefault(i => i.ProductId == product) ?? throw new IOException("That download is already over.");
    public void Move(string product, bool on) { if (on) Item(product).Restart(); else Item(product).Pause(); timer?.Change(300, Timeout.Infinite); }
    public void Cancel(string product) { Item(product).Cancel(); timer?.Change(300, Timeout.Infinite); }

    // ---------- Microsoft's catalog ----------
    static readonly string Market = Two(); static string Two() { try { return RegionInfo.CurrentRegion.TwoLetterISORegionName is { Length: 2 } c && char.IsLetter(c[0]) ? c : "US"; } catch (ArgumentException) { return "US"; } }
    static string? S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static JsonElement P(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;
    static IEnumerable<JsonElement> L(JsonElement e, string k) => P(e, k) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];
    static double N(JsonElement e, string k) => P(e, k) is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : 0;
    static async Task<JsonElement> Fetch(string url) { using var r = await Net.Http.GetAsync(url); r.EnsureSuccessStatusCode(); return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement; }
    static async Task<List<JsonElement>> Ask(IEnumerable<string> products)
    {
        var l = new List<JsonElement>(); foreach (var some in products.Where(Good).Distinct().Chunk(20)) l.AddRange(L(await Fetch($"https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds={string.Join(',', some)}&market={Market}&languages=en-us&MS-CV=DGU1mcuYo0WMMp.1"), "Products")); return l;
    }
    (string Name, bool Game)? Name(string product)
    {
        lock (jobs) if (known.TryGetValue(product, out var k)) return k;
        try { var x = Ask([product]).GetAwaiter().GetResult().FirstOrDefault(); var n = (L(x, "LocalizedProperties").Select(p => S(p, "ProductTitle")).FirstOrDefault() ?? product, S(x, "ProductKind") == "Game"); lock (jobs) known[product] = n; return n; }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }
    static (DateTime At, HashSet<string> Ids) pass;
    /// <summary>One of Microsoft's public lists, in its order. The first line is the list's own name.</summary>
    static async Task<List<string>> Listed(string id) => [.. (await Fetch($"https://catalog.gamepass.com/sigls/v2?id={id}&language=en-us&market={Market}")).EnumerateArray().Select(x => S(x, "id")).OfType<string>().Where(Good)];
    static async Task<HashSet<string>> Pass() { if (DateTime.UtcNow - pass.At > TimeSpan.FromHours(12)) pass = (DateTime.UtcNow, [.. await Listed("fdd9e2a7-0fee-49f6-ad69-4354098401ff")]); return pass.Ids; }
    public static Task<List<Sold>> Popular() => From(() => Listed("a884932a-f02b-40c8-a903-a008c23b1df1"), true);
    public static Task<List<Sold>> Recent() => From(() => Listed("163cdff5-442e-4957-97f5-1050a3546511"), true);
    public static Task<List<Sold>> Search(string q) => From(async () => [.. L(await Fetch($"https://displaycatalog.mp.microsoft.com/v7.0/productFamilies/autosuggest?market={Market}&languages=en-US&query={Uri.EscapeDataString(q)}&productFamilyNames=Games&MS-CV=DGU1mcuYo0WMMp.1"), "Results").SelectMany(r => L(r, "Products")).Select(p => S(p, "ProductId")).OfType<string>()], false);
    static async Task<List<Sold>> From(Func<Task<List<string>>> ids, bool included)
    {
        var l = await ids(); var has = await Pass(); var by = (await Ask(l)).Select(x => Read(x, has)).OfType<Sold>().DistinctBy(s => s.Id).ToDictionary(s => s.Id); return [.. l.Distinct().Select(i => by.GetValueOrDefault(Key(i))).OfType<Sold>().Where(s => !included || s.Offers[0].Pass)];
    }
    /// <summary>A game with a version for this PC. Ones that only run on a console are left out.</summary>
    internal static Sold? Read(JsonElement x, ICollection<string> pass)
    {
        var id = S(x, "ProductId"); var t = L(x, "LocalizedProperties").FirstOrDefault(); if (id is null || S(x, "ProductKind") != "Game" || S(t, "ProductTitle") is not { Length: > 0 } name) return null;
        var full = L(x, "DisplaySkuAvailabilities").Where(s => S(P(s, "Sku"), "SkuType") == "full").ToList(); var pack = full.SelectMany(s => L(P(P(s, "Sku"), "Properties"), "Packages")).Where(p => L(p, "PlatformDependencies").Any(d => S(d, "PlatformName") is "Windows.Desktop" or "Windows.Universal")).ToList(); if (pack.Count == 0) return null;
        string? Pic(params string[] kinds) => kinds.Select(k => L(t, "Images").Where(i => S(i, "ImagePurpose") == k).Select(i => S(i, "Uri")).FirstOrDefault()).FirstOrDefault(u => u != null) is { } u ? (u.StartsWith("//") ? "https:" + u : u).Replace("http://", "https://") : null; static string? Wide(string? u, int w) => u is null ? null : u + "?w=" + w;
        // Members' prices are listed too. The public one is also marked for browsing.
        static bool May(JsonElement a, string what) => L(a, "Actions").Any(y => y.GetString() == what); var sold = full.SelectMany(s => L(s, "Availabilities")).Where(a => May(a, "Purchase")).ToList(); if (sold.Any(a => May(a, "Browse"))) sold.RemoveAll(a => !May(a, "Browse"));
        var buy = sold.Select(a => P(P(a, "OrderManagementData"), "Price")).Where(p => p.ValueKind == JsonValueKind.Object).ToList(); var price = buy.OrderByDescending(p => N(p, "MSRP")).ThenBy(p => N(p, "ListPrice")).FirstOrDefault(); double now = N(price, "ListPrice"), was = N(price, "MSRP"); var coin = S(price, "CurrencyCode");
        var off = was > now && now > 0 ? (int)Math.Round((1 - now / was) * 100) : 0; var at = L(x, "MarketProperties").Select(m => S(m, "OriginalReleaseDate")).FirstOrDefault();
        return new Sold
        {
            Id = Key(id), Name = name, About = S(t, "ShortDescription") is { Length: > 0 } d ? d : null, Pic = Wide(Pic("TitledHeroArt", "SuperHeroArt", "Screenshot", "BoxArt"), 640), Hero = Wide(Pic("SuperHeroArt", "TitledHeroArt", "Screenshot"), 1920), By = S(t, "DeveloperName") is { Length: > 0 } b ? b : S(t, "PublisherName"),
            Pad = L(P(x, "Properties"), "Attributes").Any(a => S(a, "Name") == "PcGamePad"), Couch = L(P(x, "Properties"), "Attributes").Any(a => S(a, "Name") is "XblLocalMultiPlayer" or "XblLocalCoop" or "LocalMultiplayer" or "CoopSupportLocal" or "SharedSplitScreen"), Released = at is { Length: >= 10 } && string.CompareOrdinal(at, "9000") < 0 ? at[..10] : null, Size = (long)pack.Max(p => N(p, "MaxDownloadSizeInBytes")),
            Offers = [new("xbox", id, now > 0 ? Money(now, coin) : null, off > 0 ? Money(was, coin) : null, off, buy.Count > 0 && was == 0, false, pass.Contains(id))],
        };
    }
    static string Money(double n, string? coin) { try { if (RegionInfo.CurrentRegion.ISOCurrencySymbol == coin) return n.ToString("C", CultureInfo.CurrentCulture); } catch (ArgumentException) { } return $"{n:0.00} {coin}"; }
}
