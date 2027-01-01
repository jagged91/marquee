using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using MonoTorrent;
using MonoTorrent.Client;
using Universal.Core;

namespace Universal.Store;

/// <summary>A download that isn't finished. It's kept so it goes on after a restart.</summary>
internal sealed class Transfer { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Magnet { get; set; } = ""; public DateTime When { get; set; }
    /// <summary>The folder made for this download, and the one it's in.</summary>
    public string At { get; set; } = ""; public string To { get; set; } = "";
    /// <summary>The account that fetches it and what it's called there. Nothing when this PC does it by itself.</summary>
    public string? Drive { get; set; } public string? Ref { get; set; } }
/// <summary>Something that was downloaded, and what became of it.</summary>
internal sealed class Got { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public DateTime When { get; set; } public long Size { get; set; } public string At { get; set; } = ""; public string To { get; set; } = "";
    /// <summary>What was unpacked from it.</summary>
    public List<string> Out { get; set; } = []; public List<string> Archives { get; set; } = []; public bool Locked { get; set; } public string? Trouble { get; set; }
    /// <summary>The player has set it up, or looked at its files.</summary>
    public bool Set { get; set; } }

/// <summary>
/// Downloads the magnet links and torrent files the player opens in the built-in browser, by itself or through an account of theirs. It has no search and
/// no list of sites, and nothing starts before the player has said yes to that one download.
/// </summary>
internal sealed class Torrents(Settings settings, string folder, HttpMessageHandler? wire = null) : IDisposable
{
    internal sealed record Offer(string Id, string Name, long Size, string Magnet, byte[]? File);
    readonly HttpClient http = new(wire ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
    Debrid? made; public Debrid Debrid => made ??= new(settings, http); internal TimeSpan Pace = TimeSpan.FromSeconds(4);
    readonly ConcurrentDictionary<string, CancellationTokenSource> cancels = new(); readonly object gate = new(); readonly List<Offer> offers = []; volatile bool closing;
    public event Action<Job>? Changed; public event Action<Got>? Landed;
    public static string Key(string id) => "torrent:" + id;
    string FileOf(string id) => Path.Combine(folder, id + ".torrent");

    // ---------- what the browser came across ----------
    public static bool IsMagnet(string? url) => url?.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) == true;
    public Offer Found(string magnet)
    {
        if (!MagnetLink.TryParse(magnet, out var m)) throw new IOException("That magnet link isn't complete."); return Keep(new(New(), Clean(m.Name) is { Length: > 0 } n ? n : Hash(m.InfoHashes)[..12], m.Size ?? 0, magnet, null));
    }
    public Offer Found(byte[] file)
    {
        if (!Torrent.TryLoad(file, out var t)) throw new IOException("That isn't a torrent file."); var v1 = t.InfoHashes.V1 is { } h ? "urn:btih:" + h.ToHex() : "urn:btmh:1220" + t.InfoHashes.V2!.ToHex();
        return Keep(new(New(), Clean(t.Name), t.Size, $"magnet:?xt={v1}&dn={Uri.EscapeDataString(t.Name)}{string.Concat(t.AnnounceUrls.SelectMany(x => x).Distinct().Take(20).Select(x => "&tr=" + Uri.EscapeDataString(x)))}", file));
    }
    Offer Keep(Offer o) { lock (offers) { offers.Add(o); if (offers.Count > 20) offers.RemoveAt(0); } return o; }
    static string New() => Guid.NewGuid().ToString("n")[..8]; static string Hash(InfoHashes h) => h.V1OrV2.ToHex();
    static string Clean(string? n) => Regex.Replace(n ?? "", @"[\p{C}/\\]+", " ").Trim() is var s && s.Length > 150 ? s[..150] : s;

    // ---------- downloading ----------
    /// <summary>Starts one the player has agreed to. Every download gets a folder of its own, so it can be cleared away again without touching anything else.</summary>
    public string Start(string offer, string? drive, string to)
    {
        Offer o; lock (offers) o = offers.FirstOrDefault(x => x.Id == offer) ?? throw new IOException("Open that link again first."); if (drive != null) Account(drive);
        var hash = Hash(MagnetLink.Parse(o.Magnet).InfoHashes); lock (gate) if (settings.Transfers.Any(x => Hash(MagnetLink.Parse(x.Magnet).InfoHashes) == hash)) throw new IOException("That's already downloading.");
        Directory.CreateDirectory(to); var t = new Transfer { Id = o.Id, Name = o.Name, Magnet = o.Magnet, When = DateTime.Now, Drive = drive, To = Path.GetFullPath(to), At = Unpack.Free(Path.Combine(Path.GetFullPath(to), Unpack.Safe(o.Name))) };
        Directory.CreateDirectory(t.At); if (o.File != null) { Directory.CreateDirectory(folder); File.WriteAllBytes(FileOf(t.Id), o.File); } lock (gate) settings.Transfers.Add(t); settings.Save(); lock (offers) offers.Remove(o); Run(t); return t.Id;
    }
    /// <summary>Goes on with what wasn't finished the last time.</summary>
    public void Resume() { List<Transfer> l; lock (gate) l = [.. settings.Transfers]; foreach (var t in l) Run(t); }
    public void Cancel(string key) { if (cancels.TryGetValue(key, out var c)) c.Cancel(); }
    CloudDrive Account(string id) => settings.Clouds.FirstOrDefault(c => c.Id == id) ?? throw new IOException("That account isn't connected any more.");
    void Run(Transfer t)
    {
        var key = Key(t.Id); var stop = new CancellationTokenSource(); if (!cancels.TryAdd(key, stop)) return; var job = new Job { Repo = key, Name = t.Name, Stage = "looking" }; Changed?.Invoke(job);
        _ = Task.Run(async () =>
        {
            var keep = false;
            try
            {
                if (t.Drive != null) await Through(t, job, stop.Token); else await Direct(t, job, stop.Token);
                var got = new Got { Id = t.Id, Name = job.Name, When = DateTime.Now, Size = job.Total, At = t.At, To = t.To }; var files = Directory.GetFiles(t.At, "*", SearchOption.AllDirectories); foreach (var f in files) Unpack.Mark(f); got.Archives = Packed(files);
                lock (gate) { settings.Fetched.Insert(0, got); if (settings.Fetched.Count > 100) settings.Fetched.RemoveRange(100, settings.Fetched.Count - 100); }
                job.Stage = "done"; job.EntryId = null; Changed?.Invoke(job); Log.Info($"torrent: {files.Length} files"); Landed?.Invoke(got);
            }
            catch (OperationCanceledException) { if (keep = closing) return; Clear(t.At); job.Error = "Cancelled"; Changed?.Invoke(job); }
            catch (Exception e) { if (keep = closing) return; Log.Warn("torrent: " + e.Message); if (!Directory.EnumerateFiles(t.At).Any()) Clear(t.At); job.Error = e is HttpRequestException ? "The download didn't work. Check the internet connection and try again." : e is IOException ? e.Message : "The download stopped. Try again."; Changed?.Invoke(job); }
            finally { cancels.TryRemove(key, out _); if (!keep) { lock (gate) settings.Transfers.Remove(t); settings.Save(); try { File.Delete(FileOf(t.Id)); } catch (IOException) { } } }
        });
    }
    /// <summary>Only ever called with the folder that was made for one download.</summary>
    static void Clear(string at) { try { if (Directory.Exists(at)) Directory.Delete(at, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("clearing a download: " + e.Message); } }
    /// <summary>What needs unpacking. A download with programs in it is ready as it is, and its own archives belong to it. So do a whole collection's.</summary>
    internal static List<string> Packed(IReadOnlyCollection<string> files) { if (files.Any(f => Path.GetExtension(f).ToLowerInvariant() is ".exe" or ".msi")) return []; var l = files.Where(Unpack.First).ToList(); return l.Count <= 3 ? l : []; }
    static void Room(string at, long size) { if (new DriveInfo(Path.GetPathRoot(at)!) is var d && d.AvailableFreeSpace < size + (200 << 20)) throw new IOException($"Not enough free space on {d.Name} for this download."); }
    void Say(Job j, ref long last) { if (Environment.TickCount64 - last < 300) return; last = Environment.TickCount64; Changed?.Invoke(j); }

    /// <summary>The account fetches it, then this PC downloads the result from there.</summary>
    async Task Through(Transfer t, Job job, CancellationToken ct)
    {
        var c = Account(t.Drive!); job.Note = c.Name; long told = 0;
        // A connection that's gone for a moment doesn't end a download that may take hours.
        async Task<T> Patiently<T>(Func<Task<T>> ask) { for (var n = 1; ; n++) try { return await ask(); } catch (IOException e) when (n < 12 && e is not GoneException && !e.Message.Contains("signed Universal out")) { await Task.Delay(Pace * n, ct); } }
        if (t.Ref is null) { t.Ref = await Debrid.Add(c, t.Magnet, ct); settings.Save(); }
        job.Stage = "remote";
        while (true)
        {
            var s = await Patiently(() => Debrid.Look(c, t.Ref, ct)); if (s.Name is { Length: > 0 } n && !n.StartsWith("magnet:") && Clean(n) is { Length: > 0 } clean) job.Name = t.Name = clean;
            if (s.Trouble) throw new IOException($"{c.Name} couldn't get that one."); if (s.Ready) break; job.Total = 1000; job.Done = (long)(Math.Clamp(s.Part, 0, 1) * 1000); Changed?.Invoke(job); await Task.Delay(Pace, ct);
        }
        var files = await Patiently(() => Debrid.Files(c, t.Ref, ct)); job.Stage = "downloading"; job.Done = 0; job.Total = files.Sum(f => f.Size); Room(t.At, job.Total); long before = 0; Changed?.Invoke(job);
        foreach (var f in files)
        {
            var dest = Path.GetFullPath(Path.Combine(t.At, string.Join('\\', f.Path.Split('/').Select(Unpack.Safe)))); if (!Util.Under(dest, t.At)) throw new IOException("That file has a name Windows can't use."); Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (!File.Exists(dest)) await Patiently(async () => { try { await One(f, dest); return true; } catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested) { throw new IOException("The connection dropped before the download finished.", e); } });
            before += new FileInfo(dest).Length; job.Done = before;
        }
        async Task One(Debrid.Piece f, string dest)
        {
            var part = dest + ".part"; var have = File.Exists(part) ? new FileInfo(part).Length : 0; if (f.Size > 0 && have >= f.Size) { File.Delete(part); have = 0; }
            using var q = new HttpRequestMessage(HttpMethod.Get, await Debrid.Link(c, f, ct)); if (have > 0) q.Headers.Range = new RangeHeaderValue(have, null); using var r = await http.SendAsync(q, HttpCompletionOption.ResponseHeadersRead, ct); r.EnsureSuccessStatusCode(); if (r.StatusCode != HttpStatusCode.PartialContent) have = 0;
            await using (var o = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create)) await using (var i = await r.Content.ReadAsStreamAsync(ct))
            {
                var buf = new byte[1 << 17]; while (true)
                {
                    // A server that goes quiet would otherwise hold this up for good.
                    using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct); quiet.CancelAfter(TimeSpan.FromMinutes(1)); var n = await i.ReadAsync(buf, quiet.Token); if (n == 0) break; await o.WriteAsync(buf.AsMemory(0, n), ct); have += n; job.Done = before + have; Say(job, ref told);
                }
            }
            if (f.Size > 0 && have != f.Size) throw new IOException("The connection dropped before the download finished."); File.Move(part, dest);
        }
    }

    // ---------- without an account ----------
    ClientEngine? engine; readonly SemaphoreSlim starting = new(1);
    /// <summary>Nothing listens for connections from outside and the router isn't asked to let any in. That leaves fewer people to download from, but it opens nothing.</summary>
    async Task<ClientEngine> Engine()
    {
        await starting.WaitAsync(); try { return engine ??= new(new EngineSettingsBuilder { CacheDirectory = Path.Combine(folder, "cache"), AllowPortForwarding = false, AllowLocalPeerDiscovery = false, AutoSaveLoadDhtCache = true, AutoSaveLoadFastResume = true, AutoSaveLoadMagnetLinkMetadata = true, ListenEndPoints = [], DhtEndPoint = Paths.Testing || Quiet ? null : new(IPAddress.Any, 0), WebSeedDelay = TimeSpan.FromSeconds(Paths.Testing || Quiet ? 0 : 15) }.ToSettings()); } finally { starting.Release(); }
    }
    /// <summary>For tests: stays on this PC.</summary>
    internal bool Quiet; internal IEnumerable<PeerInfo> Peers = [];
    async Task Direct(Transfer t, Job job, CancellationToken ct)
    {
        var e = await Engine(); var how = new TorrentSettingsBuilder { CreateContainingDirectory = false }.ToSettings(); long told = 0;
        var m = File.Exists(FileOf(t.Id)) && Torrent.TryLoad(FileOf(t.Id), out var file) ? await e.AddAsync(file, t.At, how) : await e.AddAsync(MagnetLink.Parse(t.Magnet), t.At, how);
        var all = false;
        try
        {
            var ready = false; if (m.HasMetadata) Fits(); await m.StartAsync(); foreach (var p in Peers) await m.AddPeerAsync(p);
            void Fits() { ready = true; foreach (var f in m.Files) if (!Util.Under(Path.GetFullPath(f.FullPath), t.At)) throw new IOException("That file has a name Windows can't use."); job.Total = m.Torrent!.Size; Room(t.At, job.Total); if (Clean(m.Torrent.Name) is { Length: > 0 } n) job.Name = t.Name = n; }
            while (true)
            {
                if (!ready && m.HasMetadata) Fits(); if (m.State == TorrentState.Error) { Log.Warn("torrent engine: " + m.Error?.Exception.Message); throw new IOException("Writing the download to disk didn't work. Check the folder and its free space."); }
                if (ready) { job.Done = (long)(m.PartialProgress / 100 * job.Total); job.Stage = m.State == TorrentState.Hashing ? "checking" : job.Done == 0 && m.OpenConnections == 0 ? "looking" : "downloading"; } Say(job, ref told);
                if (ready && m.Complete && m.State is TorrentState.Seeding) { all = true; break; } await Task.Delay(500, ct);
            }
        }
        finally
        {
            // It stops sharing as soon as it's done. While it's running, sharing is how torrents work.
            try { await m.StopAsync(TimeSpan.FromSeconds(3)); await e.RemoveAsync(m, closing && !all ? RemoveMode.KeepAllData : RemoveMode.CacheDataOnly); } catch (Exception x) { Log.Warn("torrent stop: " + x.Message); }
        }
    }

    // ---------- accounts ----------
    public void Connect(CloudDrive c) { settings.Clouds.RemoveAll(x => x.Kind == c.Kind); settings.Clouds.Add(c); settings.TorrentVia ??= c.Id; settings.Save(); Log.Info("connected " + c.Kind); }
    public void Disconnect(string id) { lock (gate) foreach (var t in settings.Transfers.Where(t => t.Drive == id)) Cancel(Key(t.Id)); settings.Clouds.RemoveAll(c => c.Id == id); if (settings.TorrentVia == id) settings.TorrentVia = null; settings.Save(); }

    // ---------- what was downloaded ----------
    Got Taken(string id) { lock (gate) return settings.Fetched.FirstOrDefault(g => g.Id == id) ?? throw new IOException("That download isn't in the list any more."); }
    static bool There(string p) => File.Exists(p) || Directory.Exists(p); static string Unpacking(string id) => "torrent:unpack:" + id;
    /// <summary>What's been downloaded and is still there.</summary>
    public List<object> Shelf() { List<Got> l; lock (gate) l = [.. settings.Fetched]; return [.. l.Where(g => There(g.At)).Select(Show)]; }
    public object One(string id) => Show(Taken(id));
    object Show(Got g) => new { g.Id, g.Name, g.When, g.Size, g.Locked, g.Trouble, g.Set, packed = g.Archives.Any(File.Exists), at = g.Out.FirstOrDefault(There) ?? g.At, busy = cancels.ContainsKey(Unpacking(g.Id)) };
    public void Drop(string id) { lock (gate) settings.Fetched.RemoveAll(g => g.Id == id); settings.Save(); }
    public void Done(string id) { Taken(id).Set = true; settings.Save(); }
    public string FolderOf(string id) => Taken(id).At;
    public List<Unpack.Setup> Setups(string id) => Unpack.Setups(Taken(id).At);
    /// <summary>Unpacks what's still packed. The download stays as it is when that doesn't work.</summary>
    public void Open(string id, string? password)
    {
        var g = Taken(id); var key = Unpacking(id); var stop = new CancellationTokenSource(); if (!cancels.TryAdd(key, stop)) return; var job = new Job { Repo = key, Name = g.Name, Stage = "unpacking" }; Changed?.Invoke(job); g.Locked = false; g.Trouble = null; long told = 0;
        _ = Task.Run(() =>
        {
            try
            {
                foreach (var a in g.Archives.ToList())
                {
                    if (!File.Exists(a)) { g.Archives.Remove(a); continue; } var parts = Unpack.Parts(a); var to = Unpack.Run(a, password is { Length: > 0 } ? password : null, stop.Token, (n, all) => { job.Done = n; job.Total = all; Say(job, ref told); });
                    g.Out.Add(to); g.Archives.Remove(a); if (settings.TidyArchives) foreach (var p in parts) File.Delete(p);
                }
            }
            catch (OperationCanceledException) { job.Error = "Cancelled"; }
            catch (LockedException e) { g.Locked = true; g.Trouble = e.Message; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { g.Trouble = e.Message; Log.Warn("unpacking: " + e.Message); }
            finally { cancels.TryRemove(key, out _); settings.Save(); job.Stage = "done"; Changed?.Invoke(job); if (g.Out.Count > 0) Landed?.Invoke(g); }
        });
    }
    /// <summary>Lets the engine write down how far it is, so nothing has to be checked again the next time.</summary>
    public void Dispose() { closing = true; var l = cancels.Values.ToList(); foreach (var c in l) c.Cancel(); for (var i = 0; i < 40 && !cancels.IsEmpty; i++) Thread.Sleep(100); engine?.Dispose(); }
}
