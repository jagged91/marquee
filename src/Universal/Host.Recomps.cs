using System.IO;
using System.Text.Json;
using Universal.Core;
using Universal.Library;
using Universal.Recomps;
using Universal.Shell;

namespace Universal;

/// <summary>Calls about recompiled games.</summary>
internal sealed partial class Host
{
    readonly RecompService recomps;
    void WireRecomps()
    {
        store.Unlisted = r => recomps.Catalog.Cached.Count > 0 && recomps.Catalog.ByRepo(r)?.Unlisted == true; launcher.Recomps = recomps; art.Recomp = recomps.Art; art.Console = recomps.ArtOf; art.OriginOf = e => e.Origin ?? recomps.OriginOf(e.Name, store.RepoOf(e.Id)); recomps.Changed += Progress; recomps.Pad = () => pads.Connected.FirstOrDefault() is { } p && p.Family == "playstation" ? "playstation" : "xbox";
        recomps.Trouble = (e, why) => Say(e.CustomName ?? e.Name, why, 8);
    }
    async Task<object?> Recomp(string m, JsonElement p)
    {
        string S(string k) => p.GetProperty(k).GetString()!; string? O(string k) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null; bool F(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        switch (m)
        {
            case "recomp.front": return await recomps.Front();
            case "recomp.browse": return await recomps.Browse(O("system"), O("genre"), O("q"), O("sort") ?? "best", F("easy"));
            case "recomp.details": return await recomps.Details(S("id"));
            case "recomp.jobs": return recomps.Jobs;
            case "recomp.for": { var e = lib.Get(S("id")); return e is null ? Array.Empty<object>() : await Task.Run(() => recomps.For(e)); }
            case "recomp.install": recomps.Install(S("id"), O("tag"), async (repo, tag) => (await store.Releases(repo)).FirstOrDefault(r => r.Tag == tag) is { } r ? Store.StoreService.Choose(r.Assets, null) : null); return true;
            case "recomp.versions": { var id = S("id"); var repo = recomps.Catalog.Get(id)?.Repo ?? recomps.Have(id)?.Repo ?? ""; return (await store.Releases(repo)).Where(r => Store.StoreService.Choose(r.Assets, null) != null).Take(20).Select(r => new { r.Tag, r.Name, r.Date, r.Prerelease }); }
            case "recomp.cancel": recomps.Cancel(S("id")); return true;
            case "recomp.uninstall": await Task.Run(() => recomps.Uninstall(S("id"))); return true;
            case "recomp.adopt": return await recomps.Adopt();
            case "recomp.state": return await recomps.State(S("id"), O("game"));
            case "recomp.pick": return await recomps.PickInput(S("id"), S("input"), O("path"), O("game"));
            case "recomp.edition": return await recomps.PickEdition(S("id"), S("lead"), S("edition"), O("game"));
            case "recomp.option": recomps.SetOption(S("id"), S("option"), F("on")); return true;
            case "recomp.skip": recomps.Skip(S("id")); return true;
            case "recomp.build": await recomps.Build(S("id"), O("game")); return true;
            case "recomp.settings": return await recomps.Settings(S("id"));
            case "recomp.set": return await recomps.SetSetting(S("id"), S("setting"), p.TryGetProperty("choice", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : null, p.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null);
            case "recomp.tools": { var e = lib.Get(S("id")) ?? throw new IOException("That's no longer in the library."); return await Task.Run(() => recomps.Tools(e, store.RepoOf(e.Id), e.Recomp is null && store.InstalledList.Any(i => i.EntryId == e.Id))); }
            case "recomp.run": { var e = lib.Get(S("id")) ?? throw new IOException("That's no longer in the library."); await Task.Run(() => recomps.RunTool(e, S("path"))); return true; }
            case "recomp.act": return await recomps.Act(S("id"), S("action"));
            case "recomp.saves": return await recomps.Saves(S("id"), O("game"));
            case "recomp.restore": await recomps.Restore(S("id"), O("game"), S("name")); return true;
            default: throw new IOException("Unknown call " + m);
        }
    }
}
