using System.IO;
using System.Text.Json;
using Summa.Core;
using Summa.Library;
using Summa.Store;

namespace Summa;

/// <summary>Files emulators need from a console, and downloads that start in the built-in browser.</summary>
internal sealed partial class Host
{
    // ---------- links from the browser ----------
    string? offered;
    string Downloads() => settings.TorrentFolder is { Length: > 0 } f ? f : Paths.Testing ? Path.Combine(Paths.Data, "Downloads") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") is var d && Directory.Exists(Path.Combine(d, "Universal")) ? Path.Combine(d, "Universal") : Path.Combine(d, "Summa");
    object Accounts() => settings.Clouds.Select(c => new { c.Id, c.Name, c.Kind });
    /// <summary>A page led to a torrent. Summa comes forward and asks, and nothing is fetched before the player says yes. One question at a time, so a page can't pile them up.</summary>
    void Offer(Func<Torrents.Offer> what)
    {
        if (offered != null) return; Torrents.Offer o; try { o = what(); } catch (Exception e) when (e is IOException or FormatException or ArgumentException) { Say("That link didn't work", e is IOException ? e.Message : null); return; }
        offered = o.Id; GoHome(true); Ui(() => shell.Emit("torrent", new { o.Id, o.Name, o.Size, to = Downloads(), via = settings.Clouds.Any(c => c.Id == settings.TorrentVia) ? settings.TorrentVia : "", accounts = Accounts() }));
    }
    void ToBrowser() { offered = null; if (browser is { } b) _ = Task.Run(() => Back(b.Handle)); }
    /// <summary>Looks in a download's folder from now on. A whole drive isn't worth walking for one game, so then it's only the game's own folder.</summary>
    void Landed(Got g) { var dir = Path.GetPathRoot(g.To) == g.To || TooMuch(g.To) ? g.At : g.To; Watch(dir); _ = Scan(false); }
    void Watch(string dir) { lock (settings.ExtraFolders) if (!settings.ExtraFolders.Any(f => Util.Under(dir, f))) { settings.ExtraFolders.Add(dir); settings.Save(); } }

    CancellationTokenSource? signing; bool signedHere;
    /// <summary>Asks the service now and then whether the player has approved the code.</summary>
    async Task SignIn(Debrid.Code k, CancellationToken stop)
    {
        try
        {
            while (DateTime.UtcNow < k.Until)
            {
                await Task.Delay(k.Every * 1000, stop); CloudDrive? c; try { c = await torrents.Debrid.Approved(k, stop); } catch (IOException) { continue; } if (c is null) continue;
                stop.ThrowIfCancellationRequested(); torrents.Connect(c); if (signedHere) await shell.Dispatcher.InvokeAsync(() => browser?.Close()); shell.Emit("account", true); return;
            }
            shell.Emit("account", false);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("account sign-in", e); shell.Emit("account", false); }
    }

    /// <summary>Arcade emulators want their games the way they came, in a ZIP.</summary>
    /// <summary>Runs a setup the player chose. It's opened the way Explorer does, so Windows does its own checks and asks what it asks. What it installs turns up in the library by itself.</summary>
    void RunSetup(string id, string name, string file)
    {
        if (Paths.Testing) throw new IOException("Setup programs are blocked while testing."); Log.Info("running a setup the player chose"); var before = Stores.InstalledIn();
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(file) });
            var job = new Job { Repo = "torrent:setup:" + id, Name = name, Stage = "setup" }; shell.Emit("job", job);
            _ = Task.Run(async () =>
            {
                try { if (p != null) using (p) await p.WaitForExitAsync(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                // Many setups hand over to a second program and end. Windows' list of what's installed says when that one is done.
                var found = false; for (var i = 0; i < 40 && !found; i++)
                {
                    await Task.Delay(i == 0 ? 1500 : 15_000); var fresh = Stores.InstalledIn().Except(before, StringComparer.OrdinalIgnoreCase).Where(d => Directory.Exists(d) && !TooMuch(d)).ToList();
                    foreach (var d in fresh) Watch(d); if (found = fresh.Count > 0) await Task.Delay(3000); if (found || i is 0 or 4 or 39) await Scan(false); if (i == 0) { job.Stage = "done"; shell.Emit("job", job); }
                }
            });
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { throw new IOException("Windows was told not to run it."); }
        catch (System.ComponentModel.Win32Exception e) { throw new IOException("Windows couldn't run that setup.", e); }
    }
    async Task<object?> FileCalls(string m, JsonElement p)
    {
        string S(string k) => p.GetProperty(k).GetString()!; Entry E() => lib.Get(S("id")) ?? throw new IOException("That game isn't in the library anymore.");
        object Needs(LibraryService.EmuChoice c) { var l = backends.Suggested(c); return new { list = l, enough = Emulation.Backends.Enough(c, l), one = c.EmulatorId == "retroarch" && l.Count > 1 }; }
        LibraryService.EmuChoice Runs() => lib.Pick(E()) ?? throw new IOException("There's no emulator for this game yet.");
        switch (m)
        {
            case "needs": return await Task.Run(() => lib.Pick(E()) is { } c ? Needs(c) : new { list = Array.Empty<object>(), enough = true, one = false });
            case "needs.give": { var c = Runs(); return await Task.Run(() => { backends.Give(c, S("need"), S("path")); return Needs(c); }); }
            case "needs.look": { var c = Runs(); return await Task.Run(() => { var n = backends.Look(c, S("path")); return new { found = n, now = Needs(c) }; }); }

            case "torrents": return new { to = Downloads(), via = settings.TorrentVia ?? "", accounts = Accounts() };
            case "torrents.to": { var to = Util.Norm(S("path")); if (TooMuch(to)) throw new IOException("Choose a folder outside of Windows' own."); settings.TorrentFolder = to; settings.Save(); return to; }
            case "torrents.via": settings.TorrentVia = S("id"); settings.Save(); return true;
            case "torrent.get":
            {
                var to = Util.Norm(S("to")); if (TooMuch(to)) throw new IOException("Choose a folder outside of Windows' own."); var via = S("drive"); await Task.Run(() => torrents.Start(S("id"), via.Length > 0 ? via : null, to));
                settings.TorrentVia = via; if (to != Downloads()) settings.TorrentFolder = to; settings.Save(); ToBrowser(); return true;
            }
            case "torrent.leave": if (p.GetProperty("back").GetBoolean()) ToBrowser(); else offered = null; return true;
            case "torrent.cancel": torrents.Cancel(S("repo")); return true;

            case "accounts.signin": { signing?.Cancel(); var stop = signing = new(); signedHere = false; var k = await torrents.Debrid.Start(S("kind"), stop.Token); _ = Task.Run(() => SignIn(k, stop.Token)); return new { code = k.Shown, page = k.Page, at = k.Short }; }
            case "accounts.signin.page": signedHere = true; await OpenBrowser(S("url"), true); return true;
            case "accounts.signin.stop": signing?.Cancel(); return true;
            case "accounts.key": torrents.Connect(await torrents.Debrid.WithKey(S("kind"), S("key"))); return true;
            case "accounts.remove": torrents.Disconnect(S("id")); return true;

            case "got": return await Task.Run(torrents.Shelf);
            case "got.one": return torrents.One(S("id"));
            case "got.unpack": torrents.Open(S("id"), p.TryGetProperty("password", out var pw) ? pw.GetString() : null); return true;
            case "got.set": torrents.Done(S("id")); return true;
            case "got.drop": torrents.Drop(S("id")); return true;
            case "got.recycle": { var at = torrents.FolderOf(S("id")); if (Directory.Exists(at)) await Task.Run(() => Files.FileService.Recycle([at])); if (!Directory.Exists(at)) torrents.Drop(S("id")); _ = Scan(false); return true; }
            case "got.setups": return await Task.Run(() => torrents.Setups(S("id")));
            case "got.setup.by": { var f = S("path"); if (!torrents.Setups(S("id")).Any(s => s.Path == f)) throw new IOException("That file isn't part of this download."); return new { by = await Task.Run(() => Signature.Of(f)) }; }
            case "got.setup": { var f = S("path"); if (!torrents.Setups(S("id")).Any(s => s.Path == f)) throw new IOException("That file isn't part of this download."); RunSetup(S("id"), S("name"), f); torrents.Done(S("id")); return true; }
            default: return Unknown;
        }
    }
}
