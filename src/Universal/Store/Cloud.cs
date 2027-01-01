using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Universal.Core;

namespace Universal.Store;

/// <summary>A cloud drive or account the player connected. The password or key is only readable by this Windows account.</summary>
internal sealed class CloudDrive { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Url { get; set; } = ""; public string User { get; set; } = ""; [JsonConverter(typeof(Sealed))] public string? Password { get; set; }
    /// <summary>One of the services in <see cref="Debrid"/>, or nothing for WebDAV.</summary>
    public string? Kind { get; set; } [JsonConverter(typeof(Sealed))] public string? Refresh { get; set; } [JsonConverter(typeof(Sealed))] public string? Secret { get; set; } public DateTime Until { get; set; }
}
/// <param name="Holds">What a folder has in it: a for archives, p for programs, d for discs and cartridges. Nothing when that isn't known yet.</param>
internal sealed record CloudFile(string Path, string Name, bool Dir, long Size, DateTime? When = null, string? Holds = null);
/// <summary>Something that was downloaded, and what became of it.</summary>
internal sealed class Got { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public DateTime When { get; set; } public long Size { get; set; } public string At { get; set; } = "";
    /// <summary>What the download itself put there, and what was unpacked from it. Only these are ever removed.</summary>
    public List<string> Files { get; set; } = []; public List<string> Out { get; set; } = []; public List<string> Archives { get; set; } = []; public bool Locked { get; set; } public string? Trouble { get; set; } }

/// <summary>
/// Copies games people keep in their own cloud storage to this PC, over WebDAV, which most of those services speak, or from a debrid account. It shows what's
/// in the account and nothing else: it doesn't suggest anything or know which game a file is. Searching elsewhere only happens through <see cref="Sources"/> the player added.
/// </summary>
internal sealed class Cloud(Settings settings, HttpMessageHandler? wire = null)
{
    readonly HttpClient http = new(wire ?? new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
    Debrid? made; public Debrid Debrid => made ??= new(settings, http);
    readonly ConcurrentDictionary<string, CancellationTokenSource> cancels = new(); static readonly XNamespace D = "DAV:";
    public event Action<Job>? Changed; public event Action<string>? Landed;
    CloudDrive Of(string id) => settings.Clouds.FirstOrDefault(c => c.Id == id) ?? throw new IOException("That storage isn't connected any more.");

    /// <summary>A password only travels encrypted, except to something on the home network.</summary>
    internal static Uri Address(string s)
    {
        s = s.Trim(); if (!s.Contains("://")) s = "https://" + s; if (!Uri.TryCreate(s.TrimEnd('/') + "/", UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http") || u.UserInfo.Length > 0) throw new IOException("That isn't a web address.");
        if (u.Scheme == "http" && !Home(u.Host)) throw new IOException("That address isn't encrypted, so your password could be read on the way. Use one that starts with https."); return u;
    }
    internal static bool Home(string h) => h == "localhost" || h.EndsWith(".local") || h.EndsWith(".lan") || IPAddress.TryParse(h.Trim('[', ']'), out var ip) && (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || ip.GetAddressBytes() is [10, ..] or [192, 168, ..] or [172, >= 16 and <= 31, ..]);

    async Task<HttpResponseMessage> Send(CloudDrive c, HttpMethod how, Uri at, CancellationToken ct, long from = 0)
    {
        var root = c.Kind is null ? Address(c.Url) : null;
        for (var hops = 0; ; hops++)
        {
            using var q = new HttpRequestMessage(how, at); if (how.Method == "PROPFIND") { q.Headers.Add("Depth", "1"); q.Content = new StringContent("<?xml version=\"1.0\"?><propfind xmlns=\"DAV:\"><prop><resourcetype/><getcontentlength/><getlastmodified/><displayname/></prop></propfind>", Encoding.UTF8, "application/xml"); }
            // The sign-in only ever goes to the address the player typed. Some services send downloads on to another server, which doesn't need it.
            if (root != null && at.Scheme == root.Scheme && at.Authority == root.Authority) q.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(c.User + ":" + c.Password))); if (from > 0) q.Headers.Range = new(from, null);
            var r = await http.SendAsync(q, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)r.StatusCode is 301 or 302 or 303 or 307 or 308 && r.Headers.Location is { } next && hops < 5) { r.Dispose(); var to = next.IsAbsoluteUri ? next : new Uri(at, next); if (to.Scheme != "https" && !Home(to.Host)) throw new IOException("The storage sent the download to an address that isn't encrypted."); at = to; continue; }
            if (r.IsSuccessStatusCode) return r; var code = r.StatusCode; r.Dispose();
            throw new IOException(code switch { HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "The storage didn't accept that user name and password.", HttpStatusCode.NotFound => "There's nothing at that address.", HttpStatusCode.MethodNotAllowed => "That address isn't WebDAV storage.", _ => $"The storage answered with an error ({(int)code})." });
        }
    }

    /// <summary>What's in a folder. Paths are relative to the address, so nothing above it can be asked for.</summary>
    internal async Task<List<CloudFile>> List(CloudDrive c, string path, CancellationToken ct = default)
    {
        if (c.Kind != null) return await Debrid.List(c, path, ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(40));
        try
        {
            var root = Address(c.Url); var at = At(root, path, true); using var r = await Send(c, new HttpMethod("PROPFIND"), at, limit.Token); var t = await r.Content.ReadAsStringAsync(limit.Token);
            try { return Parse(t, root, at); } catch (System.Xml.XmlException) { throw new IOException("That address isn't WebDAV storage."); }
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested) { throw new IOException("The storage didn't answer. Check the address and the connection.", e); }
    }
    static Uri At(Uri root, string path, bool dir) => new(root, string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p is not (".." or ".")).Select(Uri.EscapeDataString)) + (dir && path.Trim('/').Length > 0 ? "/" : ""));
    internal static List<CloudFile> Parse(string xml, Uri root, Uri at)
    {
        using var x = System.Xml.XmlReader.Create(new StringReader(xml), new() { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null }); var l = new List<CloudFile>(); var top = Uri.UnescapeDataString(root.AbsolutePath); var me = Uri.UnescapeDataString(at.AbsolutePath).TrimEnd('/');
        foreach (var r in XDocument.Load(x).Descendants(D + "response"))
        {
            if (r.Element(D + "href")?.Value is not { } h || !Uri.TryCreate(root, h.Trim(), out var u)) continue; var p = Uri.UnescapeDataString(u.AbsolutePath); if (p.TrimEnd('/') == me || !p.StartsWith(top, StringComparison.Ordinal)) continue;
            var dir = r.Descendants(D + "collection").Any(); var rel = p[top.Length..].Trim('/'); var name = rel.Split('/')[^1]; if (name.Length == 0 || name is "." or "..") continue;
            l.Add(new(rel, name, dir, long.TryParse(r.Descendants(D + "getcontentlength").FirstOrDefault()?.Value, out var n) ? n : 0, DateTime.TryParse(r.Descendants(D + "getlastmodified").FirstOrDefault()?.Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var when) ? when : null, dir ? null : Debrid.Sort(name).ToString().Trim()));
        }
        return [.. l.DistinctBy(f => f.Path).OrderByDescending(f => f.Dir).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
    public Task<List<CloudFile>> List(string id, string path, bool fresh = false) { if (fresh) made?.Forget(id); return List(Of(id), path); }

    public async Task<CloudDrive> Add(string name, string url, string user, string password)
    {
        var u = Address(url); var c = new CloudDrive { Id = Guid.NewGuid().ToString("n")[..8], Name = name.Trim() is { Length: > 0 } n ? n : u.Host, Url = u.AbsoluteUri, User = user.Trim(), Password = password };
        await List(c, ""); settings.Clouds.Add(c); settings.Save(); Log.Info("cloud storage connected"); return c;
    }
    public void Remove(string id) { foreach (var (k, v) in cancels) if (k.StartsWith("cloud:" + id)) v.Cancel(); settings.Clouds.RemoveAll(c => c.Id == id); settings.Save(); made?.Forget(id); }
    public void Keep(CloudDrive c) { settings.Clouds.RemoveAll(x => x.Kind == c.Kind && c.Kind != null); settings.Clouds.Add(c); settings.Save(); Log.Info("connected " + c.Kind); }

    internal sealed record Hit(string Drive, string From, CloudFile File);
    /// <summary>Looks by name through everything that's connected. One that doesn't answer is named, and doesn't hold up the others.</summary>
    public async Task<(List<Hit> Hits, List<string> Failed, bool All)> Search(string words)
    {
        var all = true; var parts = await Task.WhenAll(settings.Clouds.ToList().Select(async c => { try { return (c, l: c.Kind != null ? await Debrid.Search(c, words) : await Through(c, words, () => all = false), bad: false); } catch (IOException e) { Log.Warn("search: " + e.Message); return (c, l: new List<CloudFile>(), bad: true); } }));
        return ([.. parts.SelectMany(p => p.l.Select(f => new Hit(p.c.Id, p.c.Name, f))).OrderBy(h => h.File.Name, StringComparer.CurrentCultureIgnoreCase)], [.. parts.Where(p => p.bad).Select(p => p.c.Name)], all);
    }
    /// <summary>WebDAV has no search of its own, so this opens folders one by one, up to a point.</summary>
    async Task<List<CloudFile>> Through(CloudDrive c, string words, Action cut)
    {
        var l = new List<CloudFile>(); var next = new Queue<string>([""]); var end = DateTime.UtcNow.AddSeconds(20); for (var n = 0; next.TryDequeue(out var at); n++) { if (n > 300 || DateTime.UtcNow > end || l.Count >= 200) { cut(); break; } foreach (var f in await List(c, at)) if (Debrid.Has(f.Name, words)) l.Add(f); else if (f.Dir) next.Enqueue(f.Path); } return l;
    }

    /// <summary>Copies a file, or a folder with everything in it. A download that stops goes on from where it was the next time.</summary>
    public void Get(string id, CloudFile f, string to, bool unpack = false)
    {
        var c = Of(id); if (!Directory.Exists(to)) throw new IOException("That folder doesn't exist any more."); var key = $"cloud:{id}:{f.Path}"; if (cancels.ContainsKey(key)) return;
        var stop = cancels[key] = new(); var job = new Job { Repo = key, Name = f.Name, Stage = "finding" }; Changed?.Invoke(job);
        _ = Task.Run(async () =>
        {
            try
            {
                var all = new List<CloudFile>(); if (f.Dir) await Walk(c, f.Path, all, 0, stop.Token); else all.Add(f); if (all.Count == 0) throw new IOException("There's nothing in that folder.");
                var at = Path.GetFullPath(to); var above = f.Path.Contains('/') ? f.Path[..(f.Path.LastIndexOf('/') + 1)] : ""; job.Total = all.Sum(x => x.Size); if (new DriveInfo(Path.GetPathRoot(at)!) is var d && d.AvailableFreeSpace < job.Total + (200 << 20)) throw new IOException($"Not enough free space on {d.Name} for this download.");
                var top = Path.GetFullPath(Path.Combine(at, Safe(f.Name))); var whole = f.Dir && !Directory.Exists(top); var mine = new List<string>(); job.Stage = "downloading"; long told = 0, before = 0;
                foreach (var x in all)
                {
                    var dest = Path.GetFullPath(Path.Combine(at, string.Join('\\', x.Path[above.Length..].Split('/').Select(Safe)))); if (!Util.Under(dest, at)) throw new IOException("That file has a name Windows can't use.");
                    if (File.Exists(dest)) { if (new FileInfo(dest).Length == x.Size) { before += x.Size; job.Done = before; mine.Add(dest); continue; } throw new IOException($"There's already a different {x.Name} in that folder."); }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!); var part = dest + ".part"; var have = File.Exists(part) ? new FileInfo(part).Length : 0; if (have >= x.Size) { File.Delete(part); have = 0; }
                    using (var r = await Send(c, HttpMethod.Get, c.Kind is null ? At(Address(c.Url), x.Path, false) : await Debrid.Link(c, x.Path, stop.Token), stop.Token, have))
                    {
                        if (r.StatusCode != HttpStatusCode.PartialContent) have = 0; await using var o = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create); await using var i = await r.Content.ReadAsStreamAsync(stop.Token); var buf = new byte[1 << 17];
                        for (int n; (n = await i.ReadAsync(buf, stop.Token)) > 0;) { await o.WriteAsync(buf.AsMemory(0, n), stop.Token); have += n; job.Done = before + have; if (Environment.TickCount64 - told > 200) { told = Environment.TickCount64; Changed?.Invoke(job); } }
                    }
                    if (x.Size > 0 && have != x.Size) throw new IOException("The connection dropped before the download finished."); File.Move(part, dest); Unpack.Mark(dest); mine.Add(dest); before += have;
                }
                var got = new Got { Id = Guid.NewGuid().ToString("n")[..8], Name = f.Name, When = DateTime.Now, Size = job.Total, At = at, Files = whole ? [top] : mine, Archives = [.. mine.Where(Unpack.First)] };
                lock (settings.Fetched) { settings.Fetched.RemoveAll(g => g.Files.Intersect(got.Files, StringComparer.OrdinalIgnoreCase).Any()); settings.Fetched.Insert(0, got); if (settings.Fetched.Count > 200) settings.Fetched.RemoveRange(200, settings.Fetched.Count - 200); } settings.Save();
                if (unpack && got.Archives.Count > 0) Open(got, null, job, stop.Token);
                job.Stage = "done"; job.Note = got.Locked ? "locked" : got.Trouble; Changed?.Invoke(job); Log.Info($"cloud: {all.Count} files to {at}"); Landed?.Invoke(at);
            }
            catch (OperationCanceledException) { job.Error = "Cancelled"; Changed?.Invoke(job); }
            catch (Exception e) { Log.Warn("cloud: " + e.Message); job.Error = e is HttpRequestException ? "The download didn't work. Check the internet connection and try again." : e.Message; Changed?.Invoke(job); }
            finally { cancels.TryRemove(key, out _); }
        });
    }
    /// <summary>Unpacks what's still packed in a download. The download stays as it is when that doesn't work.</summary>
    void Open(Got g, string? password, Job job, CancellationToken ct)
    {
        job.Stage = "unpacking"; job.Done = job.Total = 0; Changed?.Invoke(job); g.Locked = false; g.Trouble = null;
        try
        {
            foreach (var a in g.Archives.ToList())
            {
                if (!File.Exists(a)) { g.Archives.Remove(a); continue; } var parts = Unpack.Parts(a); var to = Unpack.Run(a, password, ct, (n, all) => { job.Done = n; job.Total = all; Changed?.Invoke(job); });
                g.Out.Add(to); g.Archives.Remove(a); if (settings.CloudTidy) foreach (var p in parts) { File.Delete(p); g.Files.Remove(p); }
            }
        }
        catch (LockedException e) { g.Locked = true; g.Trouble = e.Message; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { g.Trouble = e.Message; Log.Warn("unpacking: " + e.Message); }
        finally { settings.Save(); }
    }
    Got Taken(string id) => settings.Fetched.FirstOrDefault(g => g.Id == id) ?? throw new IOException("That download isn't in the list any more.");
    public void Unlock(string id, string? password)
    {
        var g = Taken(id); var key = "cloud:unpack:" + id; if (!cancels.TryAdd(key, new())) return; var stop = cancels[key]; var job = new Job { Repo = key, Name = g.Name, Stage = "unpacking" };
        _ = Task.Run(() => { try { Open(g, password is { Length: > 0 } ? password : null, job, stop.Token); job.Stage = "done"; job.Note = g.Locked ? "locked" : null; job.Error = g.Locked ? null : g.Trouble; Changed?.Invoke(job); Landed?.Invoke(g.At); } catch (OperationCanceledException) { job.Error = "Cancelled"; Changed?.Invoke(job); } finally { cancels.TryRemove(key, out _); } });
    }
    static bool There(string p) => File.Exists(p) || Directory.Exists(p);
    /// <summary>What's been downloaded and is still there.</summary>
    public object Shelf() { lock (settings.Fetched) return settings.Fetched.Select(g => { var l = g.Out.Concat(g.Files).Where(There).ToList(); return new { g.Id, g.Name, g.When, g.Size, g.Locked, g.Trouble, packed = g.Archives.Any(File.Exists), at = g.Out.FirstOrDefault(There) ?? l.FirstOrDefault(), gone = l.Count == 0, busy = cancels.ContainsKey("cloud:unpack:" + g.Id) }; }).ToList(); }
    public void Drop(string id) { lock (settings.Fetched) settings.Fetched.RemoveAll(g => g.Id == id); settings.Save(); }
    public List<string> Mine(string id) { var g = Taken(id); return [.. g.Out.Concat(g.Files).Where(There).Distinct(StringComparer.OrdinalIgnoreCase)]; }
    public List<Unpack.Setup> Setups(string id) => [.. Mine(id).SelectMany(Unpack.Setups).DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase).Take(40)];
    async Task Walk(CloudDrive c, string path, List<CloudFile> l, int depth, CancellationToken ct)
    {
        if (depth > 12 || l.Count > 20_000) throw new IOException("That folder has too much in it. Choose a smaller one."); foreach (var x in await List(c, path, ct)) if (x.Dir) await Walk(c, x.Path, l, depth + 1, ct); else l.Add(x);
    }
    internal static string Safe(string n) { n = string.Concat(n.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).TrimEnd('.', ' '); return n.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(n, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? "_" + n : n; }
    public void Cancel(string key) { if (cancels.TryGetValue(key, out var c)) c.Cancel(); }
}
