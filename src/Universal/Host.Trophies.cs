using System.Globalization;
using System.IO;
using System.Text.Json;
using Universal.Core;
using Universal.Input;
using Universal.Library;

namespace Universal;

/// <summary>Achievements from everywhere in one place, and the message when there's a new one.</summary>
internal sealed partial class Host
{
    readonly RetroAchievements retro; readonly Unlocks unlocks; TrophyOverlay? popup;
    void WireTrophies()
    {
        Trophies.Tongue = () => (settings.Language == "auto" ? CultureInfo.CurrentUICulture.Name : settings.Language) is { Length: >= 2 } l ? l[..2] : "en";
        retro.Changed += () => shell.Emit("trophies"); unlocks.XboxGame = s => Owner(s, lib.All); unlocks.Unlocked += u => { shell.Emit("trophies"); if (settings.TrophyPopups) _ = Pop(u); };
        unlocks.Over += (s, l) => { if (l.Count > 0) Sum(l); if (retro.On && s.Entry.EffectiveKind == Kind.Rom) _ = Again(true); }; unlocks.Late += l => { foreach (var g in l.GroupBy(u => u.Game)) Sum([.. g]); shell.Emit("trophies"); }; unlocks.Start();
    }
    /// <summary>One message for a whole evening, not one for each.</summary>
    void Sum(List<Unlock> l) => Tell(l.Count == 1 ? $"Achievement unlocked: {l[0].One.Name}" : $"{l.Count} achievements unlocked in {l[0].Game}", l.Count == 1 ? l[0].Game : string.Join(", ", l.Take(4).Select(u => u.One.Name)) + (l.Count > 4 ? "\u2026" : ""), "trophies", l[0].Entry);

    static readonly Dictionary<string, (string Plain, string Rare)> Tops = new() { ["en"] = ("Achievement unlocked", "Rare achievement unlocked"), ["es"] = ("Logro desbloqueado", "Logro poco com\u00FAn desbloqueado"), ["de"] = ("Erfolg freigeschaltet", "Seltener Erfolg freigeschaltet"), ["fr"] = ("Succ\u00E8s d\u00E9verrouill\u00E9", "Succ\u00E8s rare d\u00E9verrouill\u00E9"), ["pt"] = ("Conquista desbloqueada", "Conquista rara desbloqueada"), ["it"] = ("Obiettivo sbloccato", "Obiettivo raro sbloccato"), ["pl"] = ("Osi\u0105gni\u0119cie odblokowane", "Rzadkie osi\u0105gni\u0119cie odblokowane"), ["ru"] = ("\u0414\u043E\u0441\u0442\u0438\u0436\u0435\u043D\u0438\u0435 \u043F\u043E\u043B\u0443\u0447\u0435\u043D\u043E", "\u0420\u0435\u0434\u043A\u043E\u0435 \u0434\u043E\u0441\u0442\u0438\u0436\u0435\u043D\u0438\u0435 \u043F\u043E\u043B\u0443\u0447\u0435\u043D\u043E"), ["zh"] = ("\u5DF2\u89E3\u9501\u6210\u5C31", "\u5DF2\u89E3\u9501\u7A00\u6709\u6210\u5C31") };
    async Task Pop(Unlock u)
    {
        string? pic = null; if (settings.ArtOnline && u.One.Pic is { } url) try { var get = ArtService.Local([url], 128); if (await Task.WhenAny(get, Task.Delay(2500)) == get) pic = (await get)[0]; } catch (Exception e) when (e is IOException or InvalidOperationException) { } // a slow picture doesn't hold it up
        var rare = u.One.Share is > 0 and < 10; var t = Tops.GetValueOrDefault(Trophies.Tongue(), Tops["en"]);
        Ui(() => (popup ??= new()).Add(new(rare ? $"{t.Rare}, {u.One.Share.ToString("0.#", CultureInfo.CurrentUICulture)}%" : t.Plain, u.One.Name, pic is null ? null : Path.Combine(Paths.Art, pic.Replace('/', '\\')), rare, u.One.Worth > 0 ? u.Source == "xbox" ? $"{u.One.Worth} G" : $"+{u.One.Worth}" : null, settings.TrophySound ? () => TrophyOverlay.Chime(rare, settings.SoundVolume) : null)));
    }

    /// <summary>The library's own entry for a game somebody else listed. An installed one first.</summary>
    static Entry? Owner(Trophies.Set s, IEnumerable<Entry> all)
    {
        var games = all.Where(e => Kind.Playable(e.EffectiveKind)).OrderByDescending(e => e.Installed); if (s.Source == "steam") return games.FirstOrDefault(e => e.SteamAppId == s.App); if (s.Source != "xbox") return null;
        var l = games.Where(e => e.EffectiveKind != Kind.Rom).ToList(); return l.FirstOrDefault(e => e.Source == "xbox" && XboxTrophies.TitleOf(e.InstallDir) == s.App) ?? (s.Name is { } n && Titles.Key(n) is var k ? l.Where(e => Titles.Key(e.Name) == k).OrderByDescending(e => e.Source == "xbox").FirstOrDefault() : null);
    }
    IEnumerable<string> RetroSystems => lib.All.Where(e => e.EffectiveKind == Kind.Rom && e.System != null).Select(e => e.System!).Distinct();
    async Task Again(bool now = false) { if (await retro.Refresh([.. RetroSystems], now)) shell.Emit("trophies"); }

    sealed record Line(string Key, string? Id, string Source, string? Name, string? Pic, int Total, int Got, DateTime? Last, double? Rarest);
    List<Line> Lines()
    {
        var all = lib.All.ToList(); var l = new List<Line>();
        void Put(Trophies.Set s, Entry? e) { if (s.Got > 0 && e?.Hidden != true) l.Add(new(s.Key, e?.Id, s.Source, e is null ? s.Name : null, e is null ? s.Pic : null, s.Total, s.Got, s.List.Max(o => o.At), s.List.Where(o => o.Got && o.Share > 0).Select(o => (double?)o.Share).Min())); }
        var steam = all.Where(e => e.SteamAppId != null).GroupBy(e => e.SteamAppId!).ToDictionary(g => g.Key, g => g.OrderBy(e => e.Hidden).ThenByDescending(e => e.Installed).First());
        foreach (var s in Trophies.All().Values) if (steam.TryGetValue(s.App, out var e)) Put(s, e); // Steam doesn't name the others
        foreach (var s in XboxTrophies.All().Values) Put(s, Owner(s, all));
        if (!retro.On) return Order(l); var mine = retro.Mine; var roms = all.Select(e => (E: e, G: retro.GameFor(e))).Where(x => x.G != null).GroupBy(x => x.G!).ToDictionary(g => g.Key, g => g.OrderBy(x => x.E.Hidden).ThenByDescending(x => x.E.LastPlayed).First().E);
        foreach (var (g, c) in mine) if (c.Got > 0 && roms.GetValueOrDefault(g) is var e && e?.Hidden != true && (e?.Name ?? retro.NameOf(g)) is { } name) l.Add(new("ra:" + g, e?.Id, "ra", e is null ? name : null, null, c.Total, c.Got, retro.Last(g), null));
        return Order(l); static List<Line> Order(List<Line> l) => [.. l.OrderByDescending(x => x.Last).ThenByDescending(x => x.Got)];
    }
    async Task<Trophies.Set?> SetOf(string key) => key.Split(':', 2) is [var source, var app] ? source switch { "steam" => await Task.Run(() => Trophies.For(app)), "xbox" => await Task.Run(() => XboxTrophies.All().GetValueOrDefault(app)), "ra" => await retro.For(app), _ => null } : null;
    async Task<Trophies.Set?> SetOf(Entry e)
    {
        if (e.SteamAppId is { } app && await Task.Run(() => Trophies.For(app)) is { } s) return s; if (e.EffectiveKind == Kind.Rom) return retro.On && retro.GameFor(e) is { } g ? await retro.For(g) : null;
        return e.Source != "xbox" ? null : await Task.Run(() => { var all = XboxTrophies.All(); return XboxTrophies.TitleOf(e.InstallDir) is { } t && all.TryGetValue(t, out var sure) ? sure : all.Values.FirstOrDefault(x => x.Name != null && Titles.Key(x.Name) == Titles.Key(e.Name)); });
    }
    async Task<object?> Shown(Trophies.Set? t)
    {
        if (t is null) return null; var pics = settings.ArtOnline ? await ArtService.Local(t.List.Select(o => o.Secret ? "" : o.Pic ?? ""), 128) : [];
        return new { t.Key, t.Source, t.Name, t.Total, t.Got, list = t.List.Select((o, i) => new { name = o.Secret ? null : o.Name, about = o.Secret ? null : o.About, o.Got, o.At, o.Share, o.Done, o.Goal, o.Worth, o.Secret, pic = pics.ElementAtOrDefault(i) }) };
    }
    object Account() => new { user = retro.On ? settings.RaUser : null, lapsed = retro.Lapsed, steam = Stores.SteamDir != null, xbox = XboxTrophies.Here };

    async Task<object?> Trophy(string m, JsonElement p)
    {
        string S(string k) => p.GetProperty(k).GetString()!;
        switch (m)
        {
            case "trophies": if (retro.On) _ = Again(); return await Task.Run(Lines);
            case "trophies.pics": { var urls = p.GetProperty("urls").EnumerateArray().Select(u => u.GetString() ?? "").Where(u => u.StartsWith("https://")).Take(60).ToList(); return settings.ArtOnline ? await ArtService.Local(urls, 360) : []; }
            case "trophies.of": return await Shown(await SetOf(S("key")));
            case "entry.trophies": return lib.Get(S("id")) is { } e ? await Shown(await SetOf(e)) : null;
            case "trophies.account": return Account();
            case "trophies.in": await retro.SignIn(S("user").Trim(), S("password")); _ = Again(true); return Account();
            case "trophies.out": retro.SignOut(); return Account();
            case "trophies.try": await Pop(new(null, "Universal", "ra", new("Just looking", null, true, DateTime.Now, p.TryGetProperty("rare", out var r) && r.ValueKind == JsonValueKind.True ? 3.2 : 0, null, 0, 0, "", 10))); return true;
            default: return null;
        }
    }
}
