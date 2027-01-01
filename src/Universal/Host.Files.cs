using System.IO;
using System.Text.Json;
using Universal.Core;
using Universal.Library;
using Universal.Store;

namespace Universal;

/// <summary>Files emulators need from a console, and games from the player's own cloud storage.</summary>
internal sealed partial class Host
{
    /// <summary>Where games of a console usually go here: next to the ones that are there already, or a folder made for them.</summary>
    string Home(string system)
    {
        var has = lib.All.Where(e => e.System == system && e.Kind == Kind.Rom && e.Files is { Count: > 0 }).Select(e => Path.GetDirectoryName(e.Files![0].Path)!).GroupBy(d => d, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key; if (has != null && Directory.Exists(has)) return has;
        var sys = lib.Systems.First(s => s.Id == system); var to = Path.Combine(OwnFolder(), sys.Folders.FirstOrDefault() ?? system); Directory.CreateDirectory(to); settings.Save(); return to;
    }

    Sources? madeSources; Sources sources => madeSources ??= new(settings);
    CancellationTokenSource? signing; bool signedHere;
    /// <summary>Asks the service now and then whether the player has approved the code.</summary>
    async Task SignIn(Debrid.Code k, CancellationToken stop)
    {
        try
        {
            while (DateTime.UtcNow < k.Until)
            {
                await Task.Delay(k.Every * 1000, stop); CloudDrive? c; try { c = await cloud.Debrid.Approved(k, stop); } catch (IOException) { continue; } if (c is null) continue;
                stop.ThrowIfCancellationRequested(); cloud.Keep(c); if (signedHere) await shell.Dispatcher.InvokeAsync(() => browser?.Close()); shell.Emit("cloud", true); return;
            }
            shell.Emit("cloud", false);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("cloud sign-in", e); shell.Emit("cloud", false); }
    }

    /// <summary>Arcade emulators want their games the way they came, in a ZIP.</summary>
    static readonly string[] Zipped = ["arcade", "snk_neogeo_aes", "sega_naomi", "sega_model2", "sega_model3"];
    /// <summary>Runs a setup the player chose. It's opened the way Explorer does, so Windows does its own checks and asks what it asks.</summary>
    async Task RunSetup(string file)
    {
        if (Paths.Testing) throw new IOException("Setup programs are blocked while testing."); Log.Info("running a setup the player chose");
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(file) }); if (p is null) return;
            _ = Task.Run(async () => { using (p) try { await p.WaitForExitAsync(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { } await Task.Delay(1500); await Scan(false); });
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { throw new IOException("Windows was told not to run it."); }
        catch (System.ComponentModel.Win32Exception e) { throw new IOException("Windows couldn't run that setup.", e); }
        await Task.CompletedTask;
    }
    async Task<object?> FileCalls(string m, JsonElement p)
    {
        string S(string k) => p.GetProperty(k).GetString()!; Entry E() => lib.Get(S("id")) ?? throw new IOException("That game isn't in the library anymore.");
        object Needs(LibraryService.EmuChoice c) { var l = backends.Needs(c); return new { list = l, enough = Emulation.Backends.Enough(c, l), one = c.EmulatorId == "retroarch" && l.Count > 1 }; }
        LibraryService.EmuChoice Runs() => lib.Pick(E()) ?? throw new IOException("There's no emulator for this game yet.");
        switch (m)
        {
            case "needs": return await Task.Run(() => lib.Pick(E()) is { } c ? Needs(c) : new { list = Array.Empty<object>(), enough = true, one = false });
            case "needs.give": { var c = Runs(); return await Task.Run(() => { backends.Give(c, S("need"), S("path")); return Needs(c); }); }
            case "needs.look": { var c = Runs(); return await Task.Run(() => { var n = backends.Look(c, S("path")); return new { found = n, now = Needs(c) }; }); }

            case "clouds": return settings.Clouds.Select(c => new { c.Id, c.Name, c.Kind, host = c.Kind != null ? null : Uri.TryCreate(c.Url, UriKind.Absolute, out var u) ? u.Host : c.Url });
            case "clouds.add": { var c = await cloud.Add(S("name"), S("url"), S("user"), S("password")); return new { c.Id }; }
            case "clouds.signin": { signing?.Cancel(); var stop = signing = new(); signedHere = false; var k = await cloud.Debrid.Start(S("kind"), stop.Token); _ = Task.Run(() => SignIn(k, stop.Token)); return new { code = k.Shown, page = k.Page, at = k.Short }; }
            case "clouds.signin.page": signedHere = true; await OpenBrowser(S("url")); return true;
            case "clouds.signin.stop": signing?.Cancel(); return true;
            case "clouds.key": cloud.Keep(await cloud.Debrid.WithKey(S("kind"), S("key"))); return true;
            case "clouds.search": { var (hits, failed, all) = await cloud.Search(S("q")); return new { hits, failed, all }; }
            case "clouds.remove": cloud.Remove(S("id")); return true;
            case "clouds.list": return await cloud.List(S("id"), S("path"), p.TryGetProperty("fresh", out var fr) && fr.ValueKind == JsonValueKind.True);
            case "clouds.places":
            {
                var used = lib.All.Where(e => e.Kind == Kind.Rom && e.System != null).GroupBy(e => e.System!).ToDictionary(g => g.Key, g => g.Count());
                return lib.Systems.Where(s => !Policy.HandsOff(s.Id)).OrderByDescending(s => used.GetValueOrDefault(s.Id)).ThenBy(s => s.Name).Select(s => new { s.Id, s.Name });
            }
            case "clouds.get":
            {
                var to = p.TryGetProperty("system", out var sys) && sys.GetString() is { } id ? Policy.HandsOff(id) ? throw new IOException("Universal doesn't fetch games for this console.") : Home(id) : S("to"); if (TooMuch(to)) throw new IOException("Choose a folder outside of Windows' own.");
                cloud.Get(S("id"), new(S("path"), S("name"), p.GetProperty("dir").GetBoolean(), p.GetProperty("size").GetInt64()), to, p.TryGetProperty("unpack", out var up) && up.ValueKind == JsonValueKind.True && !(sys.ValueKind == JsonValueKind.String && Zipped.Contains(sys.GetString()!))); return to;
            }
            case "clouds.got": return await Task.Run(cloud.Shelf);
            case "clouds.unpack": cloud.Unlock(S("id"), p.TryGetProperty("password", out var pw) ? pw.GetString() : null); return true;
            case "clouds.drop": cloud.Drop(S("id")); return true;
            case "clouds.recycle": { var l = await Task.Run(() => cloud.Mine(S("id"))); if (l.Count > 0) await Task.Run(() => Files.FileService.Recycle([.. l])); if (!l.Any(x => File.Exists(x) || Directory.Exists(x))) cloud.Drop(S("id")); _ = Scan(false); return true; }
            case "clouds.setups": return await Task.Run(() => cloud.Setups(S("id")));
            case "clouds.setup.by": { var f = S("path"); if (!cloud.Setups(S("id")).Any(s => s.Path == f)) throw new IOException("That file isn't part of this download."); return new { by = await Task.Run(() => Signature.Of(f)) }; }
            case "clouds.setup": { var f = S("path"); if (!cloud.Setups(S("id")).Any(s => s.Path == f)) throw new IOException("That file isn't part of this download."); await RunSetup(f); return true; }
            case "sources": return settings.Sources.Select(s => new { s.Id, s.Name, host = Uri.TryCreate(s.Url, UriKind.Absolute, out var u) ? u.Host : s.Url });
            case "sources.add": await sources.Add(S("name"), S("url"), S("key")); return true;
            case "sources.remove": sources.Remove(S("id")); return true;
            case "sources.search": { var (offers, failed) = await sources.Search(S("q")); return new { offers, failed }; }
            case "sources.get": { var c = settings.Clouds.FirstOrDefault(x => x.Id == S("drive") && x.Kind != null) ?? throw new IOException("That storage isn't connected any more."); await cloud.Debrid.Add(c, await sources.Magnet(S("id"))); return true; }
            case "clouds.cancel": cloud.Cancel(S("repo")); return true;
            default: return Unknown;
        }
    }
}
