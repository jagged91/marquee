using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;

namespace Universal;

/// <summary>
/// Getting the player's own key off a website they signed in to, without a keyboard. Only runs after they asked for it, only reads the
/// one page that shows the key, and only keeps something the service accepts. Universal never presses anything on the page.
/// </summary>
internal sealed partial class Host
{
    /// <param name="Page">The address that shows the key.</param>
    /// <param name="Shows">Whether an address is the page to read.</param>
    /// <param name="Lost">Where a sign-in leaves people, when that isn't the page.</param>
    /// <param name="Try">Gets the page's address and everything on it shaped like a key. True once one works, false if none does, null if there's nothing to try yet.</param>
    internal sealed record Hunt(string Event, string Page, Func<Uri, bool> Shows, Func<Uri, bool> Lost, Func<Uri, bool> SignIn, string Shape, Func<Uri, List<string>, Task<bool?>> Try);
    CancellationTokenSource? hunting;

    Hunt Grid() => new("grid", TestPage ?? "https://www.steamgriddb.com/profile/preferences/api", u => On(u, "www.steamgriddb.com") && u.AbsolutePath.Contains("/preferences/api"), u => On(u, "www.steamgriddb.com") && !u.AbsolutePath.StartsWith("/login") && !u.AbsolutePath.StartsWith("/static"),
        u => u.Host == "steamcommunity.com" || On(u, "www.steamgriddb.com") && u.AbsolutePath.StartsWith("/login"), "^[0-9a-fA-F]{32}$", async (_, l) =>
        {
            if (l.Count == 0) return null;
            foreach (var k in l) { bool ok; try { ok = await art.TryKey(k); } catch (IOException) { ok = false; } if (ok) { settings.GridKey = k; settings.Save(); return true; } }
            return false;
        });
    Hunt Twitch() => new("igdb", "https://dev.twitch.tv/console/apps/create", u => On(u, "dev.twitch.tv") && Regex.IsMatch(u.AbsolutePath, "^/console/apps/[a-z0-9]{30}"), u => On(u, "www.twitch.tv") && u.AbsolutePath == "/", u => On(u, "www.twitch.tv") && u.AbsolutePath.StartsWith("/login") || On(u, "id.twitch.tv"), "^[a-z0-9]{30}$", async (u, l) =>
        {
            // The page's address names the application. The other thing that looks like that is the secret, and it's only there right after it was made.
            var id = Regex.Match(u.AbsolutePath, "[a-z0-9]{30}").Value; l.Remove(id); if (l.Count == 0) return null;
            foreach (var secret in l) if (await Library.Igdb.SignIn(id, secret) != null) { KeepIgdb(id, secret); return true; }
            return false;
        });
    void KeepIgdb(string? id, string? secret) { settings.IgdbId = id; settings.IgdbSecret = secret; settings.Save(); igdb.Forget(); }

    static readonly string? TestPage = Paths.Testing ? Environment.GetEnvironmentVariable("UNIVERSAL_TEST_KEYPAGE") : null;
    static bool On(Uri u, string host) => u.Scheme == "https" && u.Host == host || TestPage != null && u.IsLoopback;

    /// <summary>Fields, short pieces of text and whatever is selected, if they have the right shape.</summary>
    internal static string Reader(string shape) => $$"""
        (() => { const want = new RegExp({{JsonSerializer.Serialize(shape)}}), out = new Set(), add = (t) => { t = (t || "").trim(); if (want.test(t)) out.add(t); };
          for (const e of document.querySelectorAll("input, textarea")) add(e.value);
          for (const e of document.querySelectorAll("code, pre, span, p, div, td, strong, b, kbd, samp")) if (e.childElementCount === 0 && e.textContent.length < 200) add(e.textContent);
          add(String(getSelection())); return [...out].slice(0, 6); })()
        """;

    async Task Seek(Hunt h)
    {
        hunting?.Cancel(); var stop = hunting = new(); await OpenBrowser(h.Page); _ = Task.Run(() => Watch(h, stop.Token));
    }
    async Task Watch(Hunt h, CancellationToken stop)
    {
        var until = DateTime.Now.AddMinutes(20); var signing = false; var copied = Native.Win32.GetClipboardSequenceNumber(); var tried = new HashSet<string>(); // what was copied before this doesn't count
        try
        {
            while (DateTime.Now < until)
            {
                await Task.Delay(500, stop); var (at, found) = await await shell.Dispatcher.InvokeAsync(() => browser is { } b ? b.Look(h.Shows, Reader(h.Shape)) : Task.FromResult<(Uri?, List<string>)>((null, [])));
                if (at is null) continue; if (h.SignIn(at)) { signing = true; continue; }
                if (signing && !h.Shows(at) && h.Lost(at)) { signing = false; await shell.Dispatcher.InvokeAsync(() => browser?.Show(h.Page)); continue; }
                if (!h.Shows(at)) continue;
                // Copying still works, for a page that has changed since this was written.
                var now = Native.Win32.GetClipboardSequenceNumber(); if (now != copied) { copied = now; var t = await shell.Dispatcher.InvokeAsync(() => { try { return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText().Trim() : ""; } catch (System.Runtime.InteropServices.COMException) { return ""; } }); if (Regex.IsMatch(t, h.Shape)) found.Add(t); }
                if (found.Count == 0 || !tried.Add(string.Join("|", found))) continue;
                bool? ok; try { ok = await h.Try(at, found); } catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested) { Log.Warn(h.Event + ": " + e.Message); tried.Clear(); await Task.Delay(3000, stop); continue; }
                if (ok is null) continue; shell.Emit(h.Event, ok); if (ok == true) { Log.Info(h.Event + ": key found"); await shell.Dispatcher.InvokeAsync(() => browser?.Close()); return; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error(h.Event, e); }
    }

    async Task<object?> KeyCalls(string m, JsonElement p)
    {
        switch (m)
        {
            case "grid.open": await Seek(Grid()); return true;
            case "igdb.open": await Seek(Twitch()); return true;
            case "grid.stop" or "igdb.stop": hunting?.Cancel(); return true;
            case "igdb": return new { on = igdb.On };
            case "igdb.key":
            {
                var id = p.GetProperty("id").GetString()!.Trim(); var secret = p.GetProperty("secret").GetString()!.Trim(); if (id.Length == 0) { KeepIgdb(null, null); return true; }
                if (await Library.Igdb.SignIn(id, secret) is null) throw new IOException("Twitch didn't accept the client ID and secret for IGDB."); KeepIgdb(id, secret); return true;
            }
            default: return Unknown;
        }
    }
}
