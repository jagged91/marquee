using System.IO;
using Universal.Core;
using Universal.Library;
using Universal.Recomps;
using Universal.Shell;

namespace Universal.Store;

/// <summary>One thing Universal runs on or installed, and the newer version of it if there is one.</summary>
/// <param name="Kind">universal | emulator | core | host | recomp | game | app | addon</param>
/// <param name="Setup">Comes with its own Windows setup program, so it can't be swapped in quietly.</param>
internal sealed record Part(string Key, string Job, string Kind, string Name, string? From, string? To = null, DateTime? Date = null, string? Notes = null, long Size = 0, bool Setup = false, bool Failed = false);

/// <summary>Looks after everything that was downloaded for Universal: finds newer versions, and hands each one to whatever installed it.</summary>
internal sealed class Updater(StoreService store, RecompService recomps, AddOns addons, RemotePlay remote, Settings settings)
{
    public event Action<Job>? Changed;
    public DateTime? At { get; private set; } public List<Part> Parts { get; private set; } = [];
    readonly SemaphoreSlim one = new(1); readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> busy = new();
    static string Version => typeof(Updater).Assembly.GetName().Version!.ToString(3);
    Installed? RetroArch => store.Here.FirstOrDefault(i => i.Repo == "libretro/RetroArch" && i.Dir.Length > 0);

    public async Task<List<Part>> Look(bool now)
    {
        await one.WaitAsync();
        try { Parts = now ? await StoreService.Now(All) : await All(); At = DateTime.Now; return Parts; } finally { one.Release(); }
    }
    async Task<List<Part>> All()
    {
        using var few = new SemaphoreSlim(6); var work = new List<Task<Part?>>();
        void Ask(Part have, Func<Task<Part?>> f) => work.Add(Task.Run(async () =>
        {
            await few.WaitAsync();
            try { return await f(); } catch (Exception e) { Log.Warn($"update check {have.Name}: {e.Message}"); return have with { Failed = true }; } finally { few.Release(); }
        }));

        var self = new Part("universal", StoreService.Home, "universal", "Universal", Version);
        Ask(self, async () => await store.Newer() is { } r ? self with { To = r.Tag.TrimStart('v'), Date = r.Date, Notes = Short(r.Notes), Size = StoreService.Choose(r.Assets, @"win-x64\.zip$")?.Size ?? 0 } : self);

        foreach (var i in store.Here.Where(i => !RemotePlay.Hosts.Contains(i.Repo)))
        {
            var have = new Part(i.Repo, i.Repo, store.Item(i.Repo)?.Kind switch { "emulator" => "emulator", "app" => "app", _ => "game" }, i.Name, i.Tag, Setup: i.Dir.Length == 0);
            Ask(have, async () => await store.Newer(i) is { } n ? have with { To = n.R.Tag, Date = n.R.Date, Notes = Short(n.R.Notes), Size = n.A.Size } : have);
        }
        if (RetroArch is { } ra)
        {
            var have = new Part("cores", "cores", "core", "RetroArch cores", null);
            Ask(have, async () => { var (all, old, date) = await Emulation.Backends.OldCores(ra.Dir); return all.Count == 0 ? null : have with { From = $"{all.Count}", To = old.Count > 0 ? $"{old.Count}" : null, Date = DateTime.TryParse(date, out var d) ? d : null, Notes = old.Count > 0 ? string.Join(", ", old.Select(o => o.Core.Replace('_', ' '))) : null }; });
        }
        if (await Task.Run(RemotePlay.Find) is { } host && RemotePlay.Hosts.FirstOrDefault(h => h.EndsWith("/" + host.Name)) is { } repo)
        {
            var have = new Part(repo, repo, "host", host.Name, await Task.Run(() => RemotePlay.VersionOf(host.Name)), Setup: true);
            Ask(have, async () => await store.Latest(repo) is { Prerelease: false } r && Later(r.Tag, have.From) ? have with { To = r.Tag.TrimStart('v'), Date = r.Date, Notes = Short(r.Notes) } : have);
        }
        if (recomps.Mine.Any())
        {
            try { await recomps.Catalog.All(TimeSpan.FromHours(6)); } catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException or TaskCanceledException) { Log.Warn("update check recomps: " + e.Message); }
            var newer = recomps.Updates().ToDictionary(u => u.C.Id, u => u.R);
            foreach (var c in recomps.Mine) { var have = new Part("recomp:" + c.Id, "recomp:" + c.Id, "recomp", c.Name, c.Tag); Ask(have, () => Task.FromResult<Part?>(newer.GetValueOrDefault(c.Id) is { } r ? have with { To = r.Tag, Date = r.Released } : have)); }
        }
        foreach (var a in addons.All.Where(a => a.Repo != null && (a.Tag ?? a.Version) != null))
        {
            var have = new Part("addon:" + a.Id, "addon:" + a.Id, "addon", a.Name, a.Tag ?? a.Version);
            Ask(have, async () => await store.Latest(a.Repo!) is { } r && !Same(r.Tag, have.From) && (Later(r.Tag, have.From) || !Known(r.Tag) || !Known(have.From)) ? have with { To = r.Tag, Date = r.Date, Notes = Short(r.Notes) } : have);
        }
        foreach (var a in addons.Playnite.All().Where(a => a.Mine && a.Version != null))
        {
            var have = new Part("addon:" + a.Id, "addon:" + a.Id, "addon", a.Name, a.Version);
            Ask(have, async () => await PlayniteShelf.For(a.Id[PlayniteHost.Prefix.Length..]) is { } n && Later(n.P.Version.ToString(), a.Version) ? have with { To = n.P.Version.ToString() } : have);
        }
        return [.. (await Task.WhenAll(work)).OfType<Part>().OrderBy(p => p.To is null).ThenBy(p => Array.IndexOf(Order, p.Kind)).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
    static readonly string[] Order = ["universal", "emulator", "core", "host", "recomp", "game", "app", "addon"];
    static string? Short(string s) => s.Trim() is { Length: > 0 } t ? t.Length > 5000 ? t[..5000] : t : null;
    static System.Version? Read(string? v) => v is null ? null : System.Version.TryParse(v.TrimStart('v', 'V') is var t && t.Contains('.') ? t : t + ".0", out var x) ? new(x.Major, x.Minor, Math.Max(0, x.Build), Math.Max(0, x.Revision)) : null;
    static bool Known(string? v) => Read(v) != null; static bool Same(string a, string? b) => a.TrimStart('v', 'V').Equals(b?.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);
    internal static bool Later(string? a, string? b) => Read(a) is { } x && Read(b) is { } y && x > y;

    /// <summary>Starts one update. Progress and trouble arrive as job events, the same as for a first install.</summary>
    public void Go(string key)
    {
        var p = Parts.FirstOrDefault(x => x.Key == key && x.To != null) ?? throw new IOException("That's already up to date.");
        if (p.Kind == "recomp") { recomps.Install(key["recomp:".Length..], null, (_, _) => Task.FromResult<Asset?>(null)); return; }
        if (p.Kind is not ("core" or "addon")) { store.Install(key, null); return; }
        if (Paths.Testing && !Paths.TestStore) throw new IOException("Blocked while testing."); if (!busy.TryAdd(key, true)) return;
        var job = new Job { Repo = p.Job, Name = p.Name, Stage = "finding" }; Changed?.Invoke(job);
        _ = Task.Run(async () =>
        {
            try { if (p.Kind == "core") await Emulation.Backends.UpdateCores(RetroArch?.Dir ?? throw new IOException("RetroArch isn't installed any more."), job, j => Changed?.Invoke(j)); else await AddOn(key["addon:".Length..], job); job.Stage = "done"; }
            catch (Exception e) { Log.Error("update " + key, e); job.Error = e is IOException or LaunchException ? e.Message : "The download didn't finish. " + e.Message; }
            finally { busy.TryRemove(key, out _); Changed?.Invoke(job); }
        });
    }
    async Task AddOn(string id, Job job)
    {
        job.Stage = "installing"; Changed?.Invoke(job);
        if (!id.StartsWith(PlayniteHost.Prefix)) { await store.FetchAddOn(addons.All.First(a => a.Id == id).Repo!, addons); return; }
        var (name, _) = await PlayniteShelf.For(id[PlayniteHost.Prefix.Length..]) ?? throw new IOException("That extension isn't on Playnite's list."); var on = settings.AddOns.Remove(id);
        try { if (on) await addons.Playnite.Settle(); await PlayniteShelf.Install(name); } // it can't be replaced while it runs
        finally { if (on) { settings.AddOns.Add(id); await addons.Playnite.Settle(); } }
    }

    public int Waiting => Parts.Count(p => p.To != null && p.Kind != "core");
    /// <summary>For the daily look: what's new since the player was last told. Cores change nearly every day, so they don't count.</summary>
    public async Task<List<Part>> News()
    {
        var f = Path.Combine(Paths.Cache, "updates-told.txt"); var told = File.Exists(f) ? File.ReadAllLines(f).ToHashSet() : []; var all = (await Look(false)).Where(p => p.To != null && p.Kind != "core").ToList();
        Directory.CreateDirectory(Paths.Cache); File.WriteAllLines(f, all.Select(p => p.Key + " " + p.To)); return all.Any(p => !told.Contains(p.Key + " " + p.To)) ? all : [];
    }
}
