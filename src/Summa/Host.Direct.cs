using System.IO;
using System.Net.Http;
using System.Text.Json;
using Summa.Core;
using Summa.Library;
using Summa.Shell;
using Summa.Store;

namespace Summa;

/// <summary>Installing store games without their windows: signing in, choosing and following a download.</summary>
internal sealed partial class Host
{
    CancellationTokenSource? entering;
    /// <summary>
    /// Opens the store's own sign-in page and waits for the code it ends with. Summa reads the addresses the browser goes to and, for Epic,
    /// the one page that shows the code. It never sees the password.
    /// </summary>
    /// <returns>What to scan, when the store can be approved on a phone.</returns>
    async Task<object?> SignInTo(string store, bool page)
    {
        entering?.Cancel(); var stop = entering = new(); if (!page && (store == "steam" ? await steam.Pair(stop.Token) : await direct.Pair(store, stop.Token)) is { } phone) { stop.Token.ThrowIfCancellationRequested(); _ = Task.Run(() => Wait(store, phone, stop)); return new { phone.Show, phone.Code, phone.At }; }
        if (store == "steam") { await shell.Dispatcher.InvokeAsync(() => OpenBrowser("https://steamcommunity.com/login/home/?goto=", true)).Task.Unwrap(); _ = Task.Run(() => Wait(store, new("", null, null, SteamPage), stop)); return null; }
        var door = await direct.Open(store, stop.Token); stop.Token.ThrowIfCancellationRequested();
        await shell.Dispatcher.InvokeAsync(() => OpenBrowser(door.Page, true)).Task.Unwrap(); _ = Task.Run(() => Wait(door, stop)); return null;
    }
    async Task Wait(string store, Pairing phone, CancellationTokenSource stop)
    {
        try
        {
            await phone.Done(show => shell.Emit("direct", new { store, show }), stop.Token); if (store == "steam") { shell.Emit("direct", new { store, busy = true }); await steam.List(true, stop.Token); await clients.Now(); }
            shell.Emit("clients"); shell.Emit("direct", new { store, ok = true });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (e is IOException) Log.Warn($"signing in to {store}: {e.Message}"); else Log.Error("signing in to " + store, e); shell.Emit("clients"); shell.Emit("direct", new { store, ok = store == "steam" ? steam.On : Direct.SignedIn(store), why = e is IOException ? e.Message : "The sign-in didn't work. Try again." }); }
    }
    /// <summary>Waits for the player to sign in on Steam's page. Closing it calls the sign-in off.</summary>
    async Task SteamPage(Action<string> _, CancellationToken stop)
    {
        var mine = await shell.Dispatcher.InvokeAsync(() => browser);
        for (var until = DateTime.Now.AddMinutes(20); DateTime.Now < until && mine != null && browser == mine; await Task.Delay(1500, stop))
            if (await steam.FromPage(await shell.Cookies("https://login.steampowered.com/"), stop)) { await shell.Dispatcher.InvokeAsync(() => { if (browser == mine) mine.Close(); }); return; }
        throw new IOException("The sign-in didn't finish. Try again.");
    }
    /// <summary>Once in a while: games bought elsewhere, and newer versions of installed ones.</summary>
    async Task StoresDaily()
    {
        try { if (!wm.Sessions.Any(s => s.IsGame) && await steam.List(false) >= 0) await clients.Now(); } catch (Exception e) when (e is IOException or OperationCanceledException) { Log.Warn("steam: " + e.Message); }
        await direct.Daily();
    }
    /// <summary>Steam's own window is always there when the quiet way doesn't work.</summary>
    async Task FromSteam(Entry e)
    {
        try
        {
            await steam.Get(e); loads.Soon(); await Task.Delay(4000); var repo = "steam:" + e.SteamAppId;
            // A tiny game can be finished before anyone has looked.
            if (loads.Now.All(j => j.Repo != repo)) { shell.Emit("job", new Job { Repo = repo, Name = e.Name, Stage = "done", Error = Store.Downloads.Fresh(e.SteamAppId!) ? "Cancelled" : null, EntryId = e.Id }); await clients.Now(); }
        }
        catch (Exception x) when (x is IOException or OperationCanceledException or System.ComponentModel.Win32Exception) { Log.Warn($"steam, '{e.Name}': {x.Message}"); Say("Steam's own window takes over", x.Message); try { launcher.Install(e); Forward("steam"); } catch (LaunchException y) { Log.Warn(y.Message); } }
    }
    async Task Wait(Direct.Door door, CancellationTokenSource stop)
    {
        string? code = null; BrowserWindow? mine = null; void Going(Uri u) { if (door.Code(u) is { } c) code ??= c; }
        void Tell(bool ok, string? why = null) => shell.Emit("direct", new { store = door.Store, ok, why });
        try
        {
            mine = await shell.Dispatcher.InvokeAsync(() => { if (browser is { } b) b.Going += Going; return browser; });
            for (var until = DateTime.Now.AddMinutes(20); code is null; await Task.Delay(300, stop.Token))
            {
                if (DateTime.Now > until || mine is null || browser != mine) { if (code is null) { Tell(false); return; } break; }
                var (at, found) = await await shell.Dispatcher.InvokeAsync(() => mine.Look(door.On, door.Script)); if (at is null) continue; Going(at); code ??= found.FirstOrDefault();
            }
            await shell.Dispatcher.InvokeAsync(() => { if (browser == mine) mine?.Close(); }); shell.Emit("direct", new { store = door.Store, busy = true });
            await direct.Enter(door, code!, stop.Token); shell.Emit("clients"); Tell(true);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (e is IOException or HttpRequestException) Log.Warn($"signing in to {door.Store}: {e.Message}"); else Log.Error("signing in to " + door.Store, e); shell.Emit("clients"); Tell(Direct.SignedIn(door.Store), e is IOException ? e.Message : "The sign-in didn't work. Try again."); }
        finally { if (mine != null) await shell.Dispatcher.InvokeAsync(() => mine.Going -= Going); }
    }

    async Task<object?> DirectCalls(string m, JsonElement p)
    {
        string S(string k) => p.TryGetProperty(k, out var v) ? v.GetString() ?? "" : ""; bool F(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True; Entry E() => lib.Get(S("id")) ?? throw new IOException("That isn't in the library anymore.");
        string To() { var to = Util.Norm(S("to") is { Length: > 0 } t ? t : direct.Folder()); if (to.Length > 3 && TooMuch(to)) throw new IOException("Choose a folder outside of Windows' own."); return to.EndsWith(':') ? to + "\\" : to; }
        switch (m)
        {
            case "direct.signin": Use(S("store")); return await SignInTo(S("store"), F("page"));
            case "direct.stop": entering?.Cancel(); return true;
            case "direct.signout": if (S("store") == "steam") steam.SignOut(); else await direct.SignOut(S("store")); shell.Emit("clients"); return true;
            case "direct.can": { var e = E(); return e.Source == "steam" ? new { covers = SteamLink.Here && e.SteamAppId != null, on = steam.On, can = true, app = true, to = "", quiet = true } : direct.Can(e); }
            case "direct.size": return await direct.Size(E(), To());
            case "direct.get": if (E() is { Source: "steam" } s) { _ = Task.Run(() => FromSteam(s)); return true; } { var to = To(); direct.Get(E(), to); if (S("to").Length > 0 && !to.Equals(direct.Folder(), StringComparison.OrdinalIgnoreCase)) { settings.GamesFolder = to; settings.Save(); } return true; }
            case "direct.folder": if (S("to").Length > 0) { settings.GamesFolder = To(); settings.Save(); } return direct.Folder();
            case "direct.xbox": { var (product, name, free) = shops.Xbox(S("id")); await xbox.Get(product, name, free); return true; }
            case "direct.holds": { var at = S("repo").Split(':', 2); return at[0] is "direct" or "xbox" || at[0] == "steam" && steam.On ? new { cancel = at[0] != "steam" || Store.Downloads.Fresh(at[1]) } : null; }
            case "direct.pause" or "direct.resume" when S("repo").Split(':', 2) is ["steam" or "xbox", _] at: if (at[0] == "steam") { await steam.Move(at[1], m == "direct.resume"); loads.Soon(); } else xbox.Move(at[1], m == "direct.resume"); return true;
            case "direct.cancel" when S("repo").Split(':', 2) is ["steam" or "xbox", _] at: if (at[0] == "steam") { await steam.Cancel(at[1]); loads.Soon(); } else xbox.Cancel(at[1]); return true;
            case "direct.pause": direct.Pause(S("repo")); return true;
            case "direct.resume": direct.Resume(S("repo")); return true;
            case "direct.cancel": await direct.Cancel(S("repo")); return true;
            default: return Unknown;
        }
    }
}
