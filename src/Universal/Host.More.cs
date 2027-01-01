using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using Universal.Core;
using Universal.Library;
using Universal.Shell;
using Universal.Store;

namespace Universal;

/// <summary>The library side of the UI's calls: game pages, editing, statistics, add-ons, backups and updates.</summary>
internal sealed partial class Host
{
    readonly MetaService meta; readonly Notes notes = new(Path.Combine(Paths.Data, "notes.json"));
    /// <summary>Something worth reading later. Shown in the notifications panel.</summary>
    void Tell(string title, string? body = null, string? todo = null, string? id = null) => notes.Add(new(DateTime.Now, title, body, todo, id));
    /// <summary>New games in one message. A single one can be opened from it.</summary>
    static (string Title, string? Body, string? Do, string? Id) Arrivals(List<Entry> l, string many) => l.Count == 1 ? ($"New in your library: {l[0].CustomName ?? l[0].Name}", null, null, l[0].Id) : (many, string.Join(", ", l.Take(6).Select(e => e.CustomName ?? e.Name)) + (l.Count > 6 ? "\u2026" : ""), "games", null);
    /// <summary>There's already a message that it was installed.</summary>
    bool Told(Entry e) => notes.All.Any(n => n.Id == e.Id);
    readonly HashSet<Job> told = [];
    /// <summary>Every download reports here. How it ended is worth a message, once.</summary>
    void Progress(Job j)
    {
        shell.Emit("job", j); if (j.Error == "Cancelled" || j.Error is null && j.Stage != "done") return; lock (told) { if (told.Count > 200) told.Clear(); if (!told.Add(j)) return; }
        if (j.Error is null && j.Note != null && j.Repo.StartsWith("cloud:")) { if (j.Note == "locked") Tell($"{j.Name} needs a password", "Enter it in Settings, Stores, Downloads from your storage."); else Tell($"{j.Name} didn't unpack", j.Note); return; }
        if (j.Repo.StartsWith("cloud:unpack:")) { Tell(j.Error != null ? $"{j.Name} didn't unpack" : $"{j.Name} is unpacked", j.Error); return; }
        if (j.Error != null) Tell(j.Repo.StartsWith("cloud:") ? $"{j.Name} didn't download" : $"{j.Name} didn't install", j.Error); else if (j.Repo.StartsWith("cloud:")) Tell($"{j.Name} is downloaded", null); else if (j.EntryId != null) Tell($"{j.Name} is installed", null, null, j.EntryId);
    }

    async Task Scan(bool full)
    {
        var before = lib.All.Select(e => e.Id).ToHashSet(); await lib.Scan(full); settings.LastScan = DateTime.Now; settings.Save();
        var fresh = lib.All.Where(e => e.Installed && Kind.Playable(e.EffectiveKind) && !before.Contains(e.Id) && !Told(e)).ToList();
        if (before.Count > 0 && fresh.Count > 0) { var (t, b, d, id) = Arrivals(fresh, $"{fresh.Count} new games in your library"); Tell(t, b, d, id); }
        _ = Task.Run(async () => { await meta.Recheck(art.Wrong); await meta.Fill(); }); _ = lib.Measure();
    }
    /// <summary>After something was sent to a store, look every minute or so until it shows up.</summary>
    async Task Expect()
    {
        while (true)
        {
            await Task.Delay(75_000); if (launcher.Expecting < DateTime.Now.AddHours(-4) || lib.Scanning || wm.Sessions.Any(s => s.IsGame)) continue;
            var was = lib.All.Count(e => e.Installed); await Scan(false); if (lib.All.Count(e => e.Installed) != was) launcher.Expecting = default;
        }
    }
    async Task Daily()
    {
        await Task.Delay(8000); Upkeep.BackupIfDue(settings); Upkeep.Tidy(); if (!settings.CheckUpdates) return;
        try { if (await updater.News() is { Count: > 0 } l) Tell(l.Count == 1 ? $"{l[0].Name} {l[0].To} is ready" : $"{l.Count} updates are ready", l.Count == 1 ? "Update it in Settings, under This PC." : string.Join(", ", l.Select(x => x.Name).Take(6)), "update"); else if (updater.Waiting == 0) notes.Drop(n => n.Do == "update"); } catch (Exception e) { Log.Warn("update check: " + e.Message); }
    }

    /// <summary>From a shortcut, a link or the command line: "start 0123456789abcdef" or "show 0123456789abcdef".</summary>
    public static string? ParseCommand(string[] args)
    {
        if (RemotePlay.Command(args, Environment.GetEnvironmentVariable) is { } stream) return stream;
        var i = Array.IndexOf(args, "--start"); if (i >= 0 && i + 1 < args.Length && Regex.IsMatch(args[i + 1], "^[0-9a-f]{16}$")) return "start " + args[i + 1];
        return args.Select(a => Regex.Match(a, "^(?:universal|marquee)://(start|show)/([0-9a-f]{16})/?$", RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success) is { } m ? $"{m.Groups[1].Value.ToLowerInvariant()} {m.Groups[2].Value}" : null;
    }
    public void Do(string command)
    {
        if (RemotePlay.Read(command) is { } r) { Stream(r.On, r.Who); return; }
        var t = command.Split(' '); if (t.Length != 2 || lib.Get(t[1]) is not { } e) { GoHome(); return; }
        GoHome(); shell.Emit(t[0] == "start" ? "start" : "show", new { id = e.Id });
    }

    /// <summary>A device picked Universal, or one game, in Moonlight. By now the screen already has that device's size.</summary>
    void Stream(bool on, RemotePlay.Device who)
    {
        if (on) { remote.Began(who); Ui(shell.Cover); GoHome(); if (who.Game is { } id && lib.Get(id) is { } e && Running(id) is null) shell.Emit("start", new { id = e.Id }); else if (who.Game is { } back && Running(back) is { } r) Back(r.Hwnd); return; }
        var was = remote.Finished(); if (was?.Game is { } g && Running(g) is { } open) { shell.Emit("leaving"); _ = Task.Run(() => wm.Quit(open.S)); } Ui(shell.Cover);
    }

    static object Facts(Meta m) => new { m.Genres, m.Tags, m.Features, m.Developers, m.Publishers, m.Series, m.Regions, m.Age, m.Released, m.Critic, m.Community, m.Story, m.Extras, m.Full };

    static void SetFields(Entry e, JsonElement p, Settings settings, Func<string, bool>? just = null)
    {
        static string? T(JsonElement v) => v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } s ? s : null;
        static bool? Maybe(JsonElement v) => v.ValueKind == JsonValueKind.Null ? null : v.GetBoolean();
        static int? N(JsonElement v) => v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        foreach (var f in p.EnumerateObject())
        {
            var v = f.Value; if (just?.Invoke(f.Name) == false) continue;
            switch (f.Name)
            {
                case "fav": e.Favorite = v.GetBoolean(); break;
                case "hidden": e.Hidden = v.GetBoolean(); break;
                case "name": e.CustomName = v.GetString() is { Length: > 0 } n && n != e.Name ? n : null; break;
                case "kind": e.CustomKind = v.GetString() == e.Kind ? null : v.GetString(); break;
                case "input": e.Input = v.GetString()!; break;
                case "borderless": e.Borderless = Maybe(v); break;
                case "emulator": e.Emulator = v.GetString(); break;
                case "version": e.Version = v.GetInt32() is >= 0 and var vi && vi < e.Files?.Count ? e.Files[vi].Path : null; break;
                case "resume": e.Resume = Maybe(v); break;
                case "retro": e.Retro = v.ValueKind == JsonValueKind.Object ? v.EnumerateObject().Where(o => o.Value.ValueKind == JsonValueKind.String && Emulation.ConsoleOptions.Valid(o.Name, o.Value.GetString())).ToDictionary(o => o.Name, o => o.Value.GetString()!) is { Count: > 0 } r ? r : null : null; break;
                case "steamInput": e.SteamInput = Maybe(v); break;
                case "setUpPads": e.SetUpPads = Maybe(v); break;
                case "wii": e.Wii = T(v) is { } wii && Emulation.PadSetup.WiiWays.Contains(wii) ? wii : null; break;
                case "args": e.ExtraArgs = v.GetString(); break;
                case "status": e.Status = T(v); break;
                case "score": e.Score = N(v); break;
                case "notes": e.Notes = T(v); break;
                case "sort": e.SortName = T(v); break;
                case "lists": e.Lists = Names(v); break;
                case "addList": if (T(v) is { } a && e.Lists?.Contains(a) != true) e.Lists = [.. e.Lists ?? [], a]; break;
                case "dropList": e.Lists?.Remove(T(v) ?? ""); if (e.Lists?.Count == 0) e.Lists = null; break;
                case "edits": e.Edits = v.ValueKind == JsonValueKind.Null ? null : (e.Edits ?? new()).With(v.Deserialize<Meta>(Json.Opt), true); break;
                case "unedit": if (e.Edits is { } ed && typeof(Meta).GetProperties().FirstOrDefault(x => x.Name.Equals(T(v), StringComparison.OrdinalIgnoreCase)) is { } pr) pr.SetValue(ed, null); break;
                case "actions": e.Actions = v.Deserialize<List<PlayAction>>(Json.Opt) is { Count: > 0 } l ? l : null; if (e.Way >= (e.Actions?.Count ?? 0)) e.Way = null; break;
                case "way": e.Way = N(v); break;
                case "hooks": e.Hooks = v.ValueKind == JsonValueKind.Null ? null : v.Deserialize<Hooks>(Json.Opt); if (e.Hooks is { Before: null, Started: null, After: null }) e.Hooks = null; break;
                case "skipSharedHooks": e.SkipSharedHooks = v.GetBoolean(); break;
                case "hdr": e.Hdr = Maybe(v); break;
                case "watch": e.Watch = T(v); break;
                case "played": e.PlaySeconds = v.GetInt64(); break;
                default: continue;
            }
        }
        e.Modified = DateTime.Now;
        static List<string>? Names(JsonElement v) => v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0).Distinct().ToList() is { Count: > 0 } l ? l : null : null;
    }

    PlayniteImport? importer; PlayniteImport import => importer ??= new(lib, meta, art, settings);
    static readonly object Unknown = new();
    async Task<object?> More(string m, JsonElement p)
    {
        string S(string k) => p.GetProperty(k).GetString()!;
        string? O(string k) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool F(string k) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        string[] L(string k) => [.. p.GetProperty(k).EnumerateArray().Select(x => x.GetString()!)];
        Entry E() => lib.Get(S("id")) ?? throw new IOException("That's no longer in the library.");
        switch (m)
        {
            case "entry.page":
            {
                var e = E(); var d = await meta.Deep(e); var plays = Around.Plays.Where(x => x.Id == e.Id).ToList();
                return new { d.About, d.From, d.Links, facts = Facts(d), notes = e.Notes ?? SameGame(e.Id).Select(x => x.Notes).FirstOrDefault(x => x != null), e.SortName, edited = e.Edits is null ? [] : typeof(Meta).GetProperties().Where(x => x.GetValue(e.Edits) is not (null or false)).Select(x => char.ToLowerInvariant(x.Name[0]) + x.Name[1..]), e.Actions, e.Hooks, e.SkipSharedHooks, e.Hdr, e.Watch, dir = e.InstallDir, count = e.PlayCount, recent = plays.TakeLast(5).Reverse(), manual = Manual(e), igdb = igdb.On, canUninstall = e.Installed && e.Kind != Kind.Rom && e.Source != "github" && Stores.Uninstaller(e) != null };
            }
            case "entry.shots": return settings.ArtOnline ? (await ArtService.Local(meta.For(E()).Shots?.Take(8) ?? [])).OfType<string>().ToList() : [];
            case "entry.setmany": { var ids = L("ids"); Set(ids, p.GetProperty("set"), F("only")); return true; }
            case "entry.refresh": { var e = E(); meta.Forget(e.Id); art.Wrong(e.Id); _ = Task.Run(async () => { await meta.Fill(); shell.Emit("library"); }); return true; }
            case "games.unknown":
            {
                // Everything on this PC that isn't known to be a game, the likeliest first.
                var l = lib.All.Where(e => e.EffectiveKind == Kind.Tool && !e.Hidden && !e.NotGame && e.Launch.Type == "exe" && File.Exists(e.Launch.Target)).ToList();
                return await Task.Run(() => l.AsParallel().Select(e => (E: e, N: Matching.Likely(e.CustomName ?? e.Name, e.Launch.Target))).OrderByDescending(x => x.N).ThenBy(x => x.E.Name).Select(x => new { x.E.Id, path = x.E.Launch.Target, likely = x.N > 0 }).ToList());
            }
            case "match.search":
            {
                if (!settings.ArtOnline) throw new IOException("Looking things up online is off in Settings, under Library.");
                var l = await MetaService.Search(S("name").Trim()); var small = await ArtService.Local(l.Select(x => x.Cover ?? ""), 480);
                return l.Zip(small).Select(x => new { x.First.Name, x.First.From, x.First.Steam, x.First.Year, x.First.By, pic = x.Second });
            }
            case "entry.match":
            {
                var e = E(); var name = S("name").Trim(); var about = F("bare") ? null : await MetaService.About(name, O("steam"));
                lib.Update(e.Id, x => { x.Match = O("steam") ?? Matching.None; x.CustomName = name.Length > 0 && name != x.Name ? name : null; if (!Kind.Playable(x.EffectiveKind)) x.CustomKind = x.Kind == Kind.Game ? null : Kind.Game; x.Hidden = x.NotGame = false; x.Modified = DateTime.Now; });
                meta.Put(e.Id, about ?? new Meta()); art.Wrong(e.Id); return true;
            }
            case "entry.notgame": lib.UpdateMany(L("ids"), x => x.NotGame = true); return true;
            case "entry.banish": lib.Banish(L("ids")); return true;
            case "entry.unbanish": if (O("id") is { } one) settings.Removed.Remove(one); else settings.Removed.Clear(); settings.Save(); _ = Scan(false); return settings.Removed;
            case "entry.install": launcher.Install(E()); Forward(E().Source); return true;
            case "entry.uninstall": launcher.Uninstall(E()); Forward(E().Source); return true;
            case "entry.manual": Launcher.OpenFile(Manual(E()) ?? throw new IOException("There's no manual for this game.")); return true;
            case "entry.shortcut": { var e = E(); shell.Dispatcher.Invoke(() => SystemControl.Shortcut(e.Id, e.CustomName ?? e.Name)); return true; }
            case "entry.add":
            {
                var name = S("name").Trim(); if (name.Length == 0) throw new IOException("Give it a name first.");
                var id = Util.Hash("own:" + Guid.NewGuid()); return Shape(lib.Add(new Entry { Id = id, Name = name, Kind = Kind.Game, Source = "pc", Manual = true, Launch = new() { Type = "none" } }));
            }
            case "art.options":
            {
                var l = await art.Options(E(), S("what")); var urls = l.Select(x => (string)x.GetType().GetProperty("url")!.GetValue(x)!).Distinct().Take(18).ToList(); var small = await ArtService.Local(urls, 480, S("what") == "logo");
                return urls.Zip(small).Where(x => x.Second != null).Select(x => new { url = x.First, thumb = x.Second });
            }
            case "art.use": await art.Use(E().Id, S("what"), S("from")); return true;
            case "art.count": { var (n, none) = await Task.Run(art.Count); return new { games = n, missing = none, key = settings.GridKey is { Length: > 0 } }; }
            case "art.again": await Task.Run(art.Again); shell.Emit("library"); return true;
            case "art.missing": await Task.Run(art.Missing); return true;
            case "art.key": { var k = S("key").Trim(); if (k.Length > 0 && !await art.TryKey(k)) throw new IOException("SteamGridDB didn't accept that key."); settings.GridKey = k.Length > 0 ? k : null; settings.Save(); return true; }
            case "art.reset": art.Forget(E().Id); return true;

            case "stats":
            {
                var all = lib.All.Where(e => Kind.Playable(e.EffectiveKind) && !e.Hidden).ToList(); var same = Games(); var titles = all.GroupBy(e => same.GetValueOrDefault(e.Id) ?? e.Id).Select(g => (Top: g.MaxBy(e => e.PlaySeconds)!, All: g.ToList(), Secs: g.Sum(e => e.PlaySeconds))).ToList(); var plays = Around.Plays; var from = DateTime.Today.AddDays(-83); from = from.AddDays(-(((int)from.DayOfWeek + 6) % 7));
                object Top(IEnumerable<(string Name, long Secs)> l) => l.GroupBy(x => x.Name).Select(g => new { name = g.Key, seconds = g.Sum(x => x.Secs), count = g.Count() }).OrderByDescending(x => x.seconds).ThenByDescending(x => x.count).Take(8);
                return new
                {
                    games = titles.Count, installed = titles.Count(t => t.All.Any(e => e.Installed)), played = titles.Count(t => t.Secs > 0), seconds = all.Sum(e => e.PlaySeconds), size = all.Where(e => e.Installed).Sum(e => e.Size), fav = titles.Count(t => t.All.Any(e => e.Favorite)),
                    average = titles.Count(t => t.Secs > 0) is > 0 and var n ? all.Sum(e => e.PlaySeconds) / n : 0,
                    top = titles.Where(t => t.Secs > 0).OrderByDescending(t => t.Secs).Take(10).Select(t => new { t.Top.Id, seconds = t.Secs }), biggest = all.Where(e => e.Installed && e.Size > 0).OrderByDescending(e => e.Size).Take(10).Select(e => new { e.Id, e.Size }),
                    statuses = settings.Statuses.Select(s => new { name = s, count = titles.Count(t => t.All.Any(e => e.Status == s)) }), unsorted = titles.Count(t => t.All.All(e => e.Status is null)),
                    genres = Top(all.SelectMany(e => (meta.For(e).Genres ?? []).Select(g => (g, e.PlaySeconds)))),
                    weeks = Enumerable.Range(0, 13).Select(w => from.AddDays(w * 7)).Select(d => new { from = d, seconds = plays.Where(x => x.At >= d && x.At < d.AddDays(7)).Sum(x => x.Seconds) }),
                    year = plays.Where(x => x.At.Year == DateTime.Now.Year).Sum(x => x.Seconds),
                };
            }
            case "notes": if (F("clear")) notes.Drop(_ => true); else if (F("read")) notes.Read(); else if (O("drop") is { } gone) notes.Drop(n => n.Title == gone); return notes.All;

            case "playnite.here": return PlayniteImport.Here;
            case "playnite.look": return await import.Look();
            case "playnite.import": { var r = await import.Go(F("pictures"), F("add")); shell.Emit("library"); return r; }
            case "backups": return Upkeep.List(settings).Select(f => new { name = f.Name, at = f.LastWriteTime, size = f.Length });
            case "backups.make": await Task.Run(() => Upkeep.Backup(settings)); return true;
            case "backups.restore": Upkeep.PlanRestore(settings, S("name")); Restart(""); return true;
            case "updates": { var l = await updater.Look(F("now")); return new { at = updater.At, parts = l }; }
            case "updates.go": updater.Go(S("key")); return true;
            case "update.go":
            {
                var target = Paths.App.TrimEnd('\\'); if (!Upkeep.CanWrite(target)) throw new IOException("Windows doesn't let Universal change its own folder. Download the new version from GitHub instead.");
                var r = await store.Newer() ?? throw new IOException("You already have the newest version."); var from = await store.FetchUpdate(r); Upkeep.Backup(settings);
                Swap(Path.Combine(from, "Universal.exe"), $"--update-to \"{target}\" "); return true;
            }
            case "restart": Restart(""); return true;
            case "report": return await Task.Run(() => shell.Dispatcher.Invoke(() => Upkeep.Report(typeof(Host).Assembly.GetName().Version!.ToString(3), settings)));
            case "screens": return SystemControl.Screens();
            case "links": if (p.ValueKind == JsonValueKind.Object) SystemControl.LinksOn = F("on"); return SystemControl.LinksOn;
            case "music": return settings.MusicFolder is { } tunes && Directory.Exists(tunes) ? Directory.EnumerateFiles(tunes).Where(f => Regex.IsMatch(f, @"\.(mp3|ogg|flac|m4a|wav|opus)$", RegexOptions.IgnoreCase)).Select(f => "https://music.universal/" + Uri.EscapeDataString(Path.GetFileName(f))).ToList() : [];
            case "steam.signin": await OpenBrowser("https://store.steampowered.com/login/"); return true;
            case "steam.account": { var n = await Owned.SteamAccount(await shell.Cookies("https://store.steampowered.com")); _ = Scan(false); return n; }
        }
        return Unknown;
    }
    static void FileServiceRecycle(string dir) => Files.FileService.Recycle([dir]);
    static string? Manual(Entry e)
    {
        if (e.Edits?.Links?.FirstOrDefault(l => l.Name.Equals("Manual", StringComparison.OrdinalIgnoreCase)) is { } own) return own.Url;
        if (e.InstallDir is not { Length: > 3 } d || !Directory.Exists(d)) return null;
        try { return Directory.EnumerateFiles(d, "*manual*.pdf", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault(); } catch (IOException) { return null; }
    }
    void Restart(string args) => Swap(Paths.Exe, args);
    void Swap(string exe, string args)
    {
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, Arguments = Paths.DataArg + args + (testPort > 0 ? $"--test-port {testPort} " : "") + "--wait-for " + Environment.ProcessId }); RestoreDesktop(); Ui(Application.Current.Shutdown);
    }
}
