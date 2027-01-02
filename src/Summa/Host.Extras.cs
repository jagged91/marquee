using System.IO;
using System.Text.Json;
using Summa.Core;
using Summa.Files;
using Summa.Library;
using Summa.Native;
using Summa.Shell;
using Summa.Store;

namespace Summa;

/// <summary>The store apps and the FTP server, connected to the rest.</summary>
internal sealed partial class Host
{
    readonly Downloads loads;
    void WireExtras()
    {
        torrents.Changed += Progress; torrents.Landed += Landed; _ = Task.Run(async () => { await Task.Delay(5000); torrents.Resume(); });
        direct.Changed += Progress; steam.Changed += Progress; xbox.Changed += Progress; xbox.Start(); _ = Task.Run(async () => { await Task.Delay(20_000); direct.Pump(); while (true) { if (!lib.Scanning) await StoresDaily(); await Task.Delay(TimeSpan.FromHours(1)); } });
        clients.Changed += Progress; notes.Changed += l => shell.Emit("notes", l);
        // The library hears about it a little later by itself. Looking now means the message can open the game.
        loads.Changed += j => shell.Emit("job", j); loads.Finished += j => { Tell($"{j.Name} is installed", null, null, j.EntryId); _ = clients.Now(); }; loads.Start();
        clients.Arrived += c => { shell.Emit("clients"); Say($"{c.Name} is installed", "Sign in to it and your games turn up here by themselves."); GoHome(); };
        clients.Found += (c, l) => { shell.Emit("clients"); l.RemoveAll(Told); if (l.Count > 0) { var (t, b, d, id) = Arrivals(l, $"New from {c.Name}: {l.Count} games"); Say(t); Tell(t, b, d, id); } _ = Task.Run(async () => { await meta.Fill(); shell.Emit("library"); }); };
        _ = Task.Run(async () => { await Task.Delay(15_000); clients.Watch(); }); // after the scan that every start does
        ftp.Changed += () => shell.Emit("ftp"); ftp.Received += Landed; if (settings.Ftp) ftp.Start(settings.FtpPort);
    }

    /// <summary>
    /// Brings a store's app forward once it has been handed a link. One that was already open can't do that by itself:
    /// Windows only lets the program in front give its place away, and that's this one.
    /// </summary>
    void Forward(string store, string? program = null)
    {
        if (Paths.Testing || !wm.Active) return;
        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 16; i++)
            {
                await Task.Delay(i == 0 ? 900 : 500); if (!wm.Active || Win32.GetForegroundWindow() != shell.Handle) return; // it came by itself, or the player went elsewhere
                long Size(Win w) => Win32.IsIconic(w.Hwnd) || !Win32.GetWindowRect(w.Hwnd, out var r) ? 0 : (long)r.W * r.H;
                if (wm.List().Where(w => program is null ? Around.StoreOf(w.Exe) == store : Path.GetFileNameWithoutExtension(w.Exe).Equals(program, StringComparison.OrdinalIgnoreCase)).MaxBy(Size) is not { } w) continue;
                Log.Info($"bringing {store} forward: '{w.Title}'"); Back(w.Hwnd); return;
            }
        });
    }

    // ---------- FTP ----------
    Timer? landed; int fresh;
    /// <summary>Several files usually arrive in a row, so the library looks once they've stopped.</summary>
    void Landed(string file) { Interlocked.Increment(ref fresh); landed ??= new(_ => { if (wm.Sessions.Any(s => s.IsGame) || lib.Scanning) { landed!.Change(30_000, Timeout.Infinite); return; } var n = Interlocked.Exchange(ref fresh, 0); if (n == 0) return; Say(n == 1 ? "A file arrived" : $"{n} files arrived", "Looking for new games among them."); _ = Scan(false); }); landed.Change(8000, Timeout.Infinite); }
    FtpServer.Rules FtpRules() => new(settings.FtpUser, settings.FtpPassword ?? Guid.NewGuid().ToString(), settings.FtpAccess, Named(settings.FtpFolders));
    /// <summary>Each folder goes by its own name. Two called the same get a number.</summary>
    internal static List<(string Name, string Path)> Named(IEnumerable<string> folders)
    {
        var l = new List<(string, string)>(); var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in folders) { var n = Path.GetFileName(f.TrimEnd('\\', '/')) is { Length: > 0 } x ? x : f[..1] + " drive"; var name = n; for (var i = 2; !used.Add(name); i++) name = $"{n} ({i})"; l.Add((name, f)); }
        return l;
    }
    static readonly string[] Usual = ["nintendo_nes", "nintendo_super_nes", "nintendo_64", "nintendo_gamecube", "nintendo_wii", "nintendo_gameboy", "nintendo_gameboycolor", "nintendo_gameboyadvance", "nintendo_ds", "sony_playstation", "sony_playstation2", "sony_psp", "sega_genesis", "sega_saturn", "sega_dreamcast"];
    /// <summary>
    /// A folder made for this, with one inside for each console, and nothing else. Folders that happen to hold games can hold
    /// anything, so sharing one of those is always the player's own choice.
    /// </summary>
    string OwnFolder()
    {
        var own = Path.Combine(Paths.Data, "Games"); var used = lib.All.Where(e => e.Kind == Kind.Rom).Select(e => e.System).ToHashSet();
        foreach (var s in lib.Systems.Where(s => !s.Id.StartsWith("nintendo_switch") && s.Folders.Count > 0 && (Usual.Contains(s.Id) || used.Contains(s.Id)))) Directory.CreateDirectory(Path.Combine(own, s.Folders[0]));
        Directory.CreateDirectory(own); if (!settings.ExtraFolders.Contains(own)) settings.ExtraFolders.Add(own); return own;
    }
    /// <summary>Sharing the Windows drive or someone's whole profile would hand out passwords and keys along with the games.</summary>
    internal static bool TooMuch(string dir) => new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData }.Any(f => Util.Under(Environment.GetFolderPath(f), dir)) || Util.Under(dir, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    object FtpState() => new { on = settings.Ftp, running = ftp.On, error = settings.Ftp ? ftp.Error : null, port = settings.FtpPort, user = settings.FtpUser, password = settings.FtpPassword, access = settings.FtpAccess, folders = Named(settings.FtpFolders).Select(f => new { name = f.Name, path = f.Path }), addresses = FtpServer.Addresses(), connected = ftp.Connected };

    /// <summary>Turns a store on or off. Getting its app or signing in to it turns it on as well.</summary>
    void Use(string store, bool on = true) { if (on ? settings.StoresOff.Remove(store) : !settings.StoresOff.Contains(store)) { if (!on) settings.StoresOff = [.. settings.StoresOff, store]; settings.Save(); } }

    async Task<object?> Extra(string m, JsonElement p)
    {
        string S(string k) => p.GetProperty(k).GetString()!;
        switch (m)
        {
            case "clients": return await Task.Run(clients.List);
            case "clients.install": Use(S("id")); clients.Install(S("id")); return true;
            case "clients.use": // one store on or off, or in the first set-up the whole list of those in use
                if (p.TryGetProperty("ids", out var ids)) { var use = ids.EnumerateArray().Select(x => x.GetString()!).ToHashSet(); settings.StoresOff = [.. Library.Stores.Names.Where(n => !use.Contains(n))]; settings.Save(); } else Use(S("id"), p.GetProperty("on").GetBoolean());
                _ = Task.Run(() => lib.Refresh()); return await Task.Run(clients.List);
            case "clients.cancel": clients.Cancel(S("id")); return true;
            case "clients.open": clients.Open(S("id")); Forward(S("id"), S("id") == "xbox" ? "XboxPcApp" : null); return true;
            case "downloads.open": { var at = S("repo").Split(':')[0]; if (at == "steam") clients.Downloads(); else clients.Open(at); Forward(at); return true; }
            case "clients.look": if (S("id") == "steam" && steam.On) await steam.List(true); if (Direct.SignedIn(S("id"))) await direct.Sync(S("id")); await clients.Now(); return await Task.Run(clients.List);

            case "ftp": return FtpState();
            case "ftp.set":
            {
                var was = (settings.Ftp, settings.FtpPort, settings.FtpUser, settings.FtpPassword);
                foreach (var f in p.EnumerateObject())
                    switch (f.Name)
                    {
                        case "on": settings.Ftp = f.Value.GetBoolean(); break;
                        case "port": settings.FtpPort = f.Value.GetInt32() is var n and >= 1 and <= 65535 ? n : throw new IOException("A port is a number from 1 to 65535."); break;
                        case "user": settings.FtpUser = f.Value.GetString()!.Trim() is { Length: > 0 } u ? u : "summa"; break;
                        case "password": settings.FtpPassword = f.Value.GetString()!.Trim() is var w && w.Length == 0 ? FtpServer.NewPassword() : w.Length >= 6 ? w : throw new IOException("Use at least 6 characters."); break;
                        case "access": settings.FtpAccess = f.Value.GetString() is "read" or "add" or "full" ? f.Value.GetString()! : "add"; break;
                        case "folders": if (f.Value.EnumerateArray().Any(x => TooMuch(x.GetString()!))) throw new IOException("That would share Windows or your personal settings too. Choose a folder with only games in it."); settings.FtpFolders = [.. f.Value.EnumerateArray().Select(x => Util.Norm(x.GetString()!)).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)]; break;
                    }
                if (settings.Ftp) { settings.FtpPassword ??= FtpServer.NewPassword(); if (settings.FtpFolders.Count == 0 && !p.TryGetProperty("folders", out _)) settings.FtpFolders = [OwnFolder()]; }
                settings.Save(); if (was != (settings.Ftp, settings.FtpPort, settings.FtpUser, settings.FtpPassword)) { if (settings.Ftp) ftp.Start(settings.FtpPort); else ftp.Stop(); }
                return FtpState();
            }
        }
        return Unknown;
    }
}
