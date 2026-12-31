using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Universal.Core;

namespace Universal.Files;

/// <summary>
/// A small FTP server, off unless the player turns it on, so another device can send games here the way it's done with consoles.
/// It shows only the chosen folders, answers only devices on the home network, always wants the password, and can encrypt.
/// </summary>
internal sealed class FtpServer(Func<FtpServer.Rules> now) : IDisposable
{
    /// <param name="Folders">Name shown to the device, and the folder behind it.</param>
    /// <param name="Access">read: download only. add: also upload new files. full: also replace, rename and delete.</param>
    internal sealed record Rules(string User, string Password, string Access, IReadOnlyList<(string Name, string Path)> Folders);
    /// <summary>A file arrived whole.</summary>
    public event Action<string>? Received; public event Action? Changed;
    Rules Current => now(); TcpListener? door; CancellationTokenSource? stop; readonly ConcurrentDictionary<Guid, string> inside = new(); readonly ConcurrentDictionary<IPAddress, (int Wrong, DateTime At)> strikes = new(); X509Certificate2? cert;
    public int Port { get; private set; } public string? Error { get; private set; } public bool On => door != null; public int Connected => inside.Count;
    internal Func<IPAddress, bool> Allow = Nearby; const int Most = 12;

    public void Start(int port)
    {
        Stop(); Error = null;
        try
        {
            var l = new TcpListener(IPAddress.IPv6Any, port); l.Server.DualMode = true; l.Start(); door = l; Port = ((IPEndPoint)l.LocalEndpoint).Port; stop = new(); _ = Accept(l, stop.Token); Log.Info($"ftp: listening on {Port}");
        }
        catch (SocketException e) { Error = e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied ? $"Another program is using port {port}." : e.Message; door = null; Log.Warn("ftp: " + e.Message); }
        Changed?.Invoke();
    }
    public void Stop() { stop?.Cancel(); door?.Stop(); door = null; inside.Clear(); }
    public void Dispose() { Stop(); cert?.Dispose(); }

    /// <summary>Home networks, this PC, and private tunnels like Tailscale. Never the open internet.</summary>
    internal static bool Nearby(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4(); if (IPAddress.IsLoopback(a)) return true; var b = a.GetAddressBytes();
        return a.AddressFamily == AddressFamily.InterNetwork ? b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and < 128 : a.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC;
    }
    /// <summary>This PC's addresses on the home network, the likeliest first.</summary>
    public static List<string> Addresses() => [.. System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
        .Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))).SelectMany(p => p.UnicastAddresses).Select(u => u.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && Nearby(a) && a.GetAddressBytes()[0] != 169).Select(a => a.ToString()).Distinct()];
    public static string NewPassword() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 8);

    async Task Accept(TcpListener l, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
            try
            {
                var c = await l.AcceptTcpClientAsync(ct); var who = ((IPEndPoint)c.Client.RemoteEndPoint!).Address; if (who.IsIPv4MappedToIPv6) who = who.MapToIPv4();
                if (!Allow(who) || inside.Count >= Most) { Log.Warn("ftp: turned away " + (inside.Count >= Most ? "a device, too many at once" : "an address outside the home network")); c.Dispose(); continue; }
                _ = Task.Run(() => Serve(c, who, ct), ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { if (ct.IsCancellationRequested || door != l) return; await Task.Delay(200, CancellationToken.None); }
    }

    async Task Serve(TcpClient c, IPAddress who, CancellationToken ct)
    {
        var id = Guid.NewGuid(); inside[id] = who.ToString(); Changed?.Invoke();
        try { using (c) { c.NoDelay = true; await new Visit(this, c, who).Run(ct); } }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or System.Security.Authentication.AuthenticationException) { }
        catch (Exception e) { Log.Error("ftp", e); }
        finally { inside.TryRemove(id, out _); Changed?.Invoke(); }
    }

    bool Locked(IPAddress a) => strikes.TryGetValue(a, out var s) && s.Wrong >= 5 && DateTime.UtcNow - s.At < TimeSpan.FromMinutes(5);
    void Strike(IPAddress a) => strikes.AddOrUpdate(a, (1, DateTime.UtcNow), (_, s) => DateTime.UtcNow - s.At > TimeSpan.FromMinutes(5) ? (1, DateTime.UtcNow) : (s.Wrong + 1, DateTime.UtcNow));
    static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
    readonly object making = new();
    /// <summary>Made on the spot and only good for this run: the device can't check who it belongs to anyway, but nobody can listen in.</summary>
    X509Certificate2 Cert()
    {
        lock (making)
        {
            if (cert != null) return cert; using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256); var r = new CertificateRequest("CN=Universal", k, HashAlgorithmName.SHA256);
            using var c = r.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1)); return cert = X509CertificateLoader.LoadPkcs12(c.Export(X509ContentType.Pfx), null);
        }
    }

    /// <summary>One device's connection.</summary>
    sealed class Visit(FtpServer s, TcpClient c, IPAddress who)
    {
        Stream line = c.GetStream(); Rules r = s.Current; bool inn, tls, wrapped; string? user, renaming; string at = "/"; long from; TcpListener? data; static readonly UTF8Encoding Utf = new(false);
        readonly byte[] buf = new byte[4096]; int have, pos;

        async Task Say(string t, CancellationToken ct) => await line.WriteAsync(Utf.GetBytes(t + "\r\n"), ct);
        async Task<string?> Hear(CancellationToken ct)
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct); idle.CancelAfter(TimeSpan.FromMinutes(inn ? 15 : 1)); var b = new List<byte>();
            while (b.Count < 4096)
            {
                if (pos == have) { have = await line.ReadAsync(buf, idle.Token); pos = 0; if (have == 0) return null; }
                var x = buf[pos++]; if (x == '\n') return Utf.GetString([.. b]).TrimEnd('\r'); b.Add(x);
            }
            return null; // nothing real is this long
        }

        public async Task Run(CancellationToken ct)
        {
            await Say("220 Universal", ct);
            try
            {
                while (await Hear(ct) is { } l)
                {
                    var i = l.IndexOf(' '); var cmd = (i < 0 ? l : l[..i]).ToUpperInvariant(); var arg = i < 0 ? "" : l[(i + 1)..]; string say;
                    if (cmd == "QUIT") { await Say("221 Bye", ct); return; }
                    if (cmd == "AUTH") { if (arg.ToUpperInvariant() is not ("TLS" or "SSL") || tls) { await Say("504 Only TLS", ct); continue; } await Say("234 Go ahead", ct); have = pos = 0; var t = new SslStream(line); await t.AuthenticateAsServerAsync(s.Cert(), false, false); line = t; tls = true; continue; }
                    try { say = inn || cmd is "USER" or "PASS" or "SYST" or "FEAT" or "OPTS" or "NOOP" or "PBSZ" or "PROT" ? await Do(cmd, arg, ct) : "530 Sign in first"; }
                    catch (FileNotFoundException) { say = "550 Not found"; } catch (DirectoryNotFoundException) { say = "550 Not found"; } catch (UnauthorizedAccessException) { say = "550 Not allowed"; }
                    catch (Exception e) when (e is IOException or SocketException or ArgumentException or NotSupportedException) { say = "451 " + e.Message.ReplaceLineEndings(" "); }
                    await Say(say, ct); if (say.StartsWith("421")) return;
                }
            }
            finally { data?.Stop(); }
        }

        // ---------- places ----------
        /// <summary>What the device means by a path, as a clean one that can't climb out of the top.</summary>
        internal static string Clean(string at, string p)
        {
            var l = new List<string>(); foreach (var x in ((p.StartsWith('/') ? "" : at + "/") + p).Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)) { if (x == ".") continue; if (x == "..") { if (l.Count > 0) l.RemoveAt(l.Count - 1); } else l.Add(x); }
            return "/" + string.Join('/', l);
        }
        /// <summary>The real path, or nothing for the top, which is only a list of the shared folders.</summary>
        string? Real(string v)
        {
            var t = v.Split('/', StringSplitOptions.RemoveEmptyEntries); if (t.Length == 0) return null; var f = r.Folders.FirstOrDefault(f => f.Name.Equals(t[0], StringComparison.OrdinalIgnoreCase)); if (f.Path is null) throw new DirectoryNotFoundException();
            // Windows reads "file:stream", trailing dots and names like NUL in its own way, so none of them get through.
            foreach (var x in t.Skip(1)) if (x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || x.EndsWith('.') || x.EndsWith(' ') || System.Text.RegularExpressions.Regex.IsMatch(x, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) throw new IOException("That name can't be used.");
            var root = Path.GetFullPath(f.Path); var p = Path.GetFullPath(Path.Combine([root, .. t.Skip(1)])); if (!p.Equals(root, StringComparison.OrdinalIgnoreCase) && !p.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException();
            return p;
        }
        string Must(string arg) => Real(Clean(at, arg)) ?? throw new UnauthorizedAccessException();
        /// <summary>A shared folder itself can't be renamed or deleted from outside.</summary>
        string Inner(string arg) { var v = Clean(at, arg); return v.Count(x => x == '/') > 1 ? Real(v)! : throw new UnauthorizedAccessException(); }
        void Need(string what) { if (what == "add" ? r.Access == "read" : r.Access != "full") throw new UnauthorizedAccessException(); }
        IEnumerable<FileSystemInfo> Inside(string v)
        {
            if (Real(v) is not { } p) return r.Folders.Where(f => Directory.Exists(f.Path)).Select(f => new DirectoryInfo(f.Path)); if (File.Exists(p)) return [new FileInfo(p)]; var d = new DirectoryInfo(p); if (!d.Exists) throw new DirectoryNotFoundException();
            return d.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }).Where(f => !f.Name.EndsWith(Part, StringComparison.Ordinal));
        }
        string NameOf(FileSystemInfo f, bool top) => top ? r.Folders.First(x => Path.GetFullPath(x.Path).Equals(f.FullName, StringComparison.OrdinalIgnoreCase)).Name : f.Name;
        const string Part = ".universal-part";
        static string Facts(FileSystemInfo f) => $"type={(f is DirectoryInfo ? "dir" : "file")};{(f is FileInfo x ? $"size={x.Length};" : "")}modify={f.LastWriteTimeUtc:yyyyMMddHHmmss};";
        static string Unix(FileSystemInfo f, string name) { var t = f.LastWriteTime; var en = CultureInfo.InvariantCulture; return $"{(f is DirectoryInfo ? "drwxr-xr-x" : "-rw-r--r--")} 1 universal universal {(f is FileInfo x ? x.Length : 0),13} {t.ToString("MMM dd", en)} {(t > DateTime.Now.AddDays(-180) ? t.ToString("HH:mm", en) : t.ToString(" yyyy", en))} {name}"; }

        // ---------- commands ----------
        async Task<string> Do(string cmd, string arg, CancellationToken ct)
        {
            if (cmd != "REST" && cmd is not ("RETR" or "STOR" or "PASV" or "EPSV" or "TYPE")) from = 0;
            switch (cmd)
            {
                case "USER": user = arg; inn = false; return "331 Password, please";
                case "PASS":
                    if (s.Locked(who)) return "421 Too many wrong passwords. Try again in five minutes.";
                    r = s.Current; if (user is null || !Same(user.ToLowerInvariant(), r.User.ToLowerInvariant()) | !Same(arg, r.Password)) { s.Strike(who); await Task.Delay(700, ct); return "530 Wrong name or password"; }
                    s.strikes.TryRemove(who, out _); inn = true; return "230 Welcome";
                case "SYST": return "215 UNIX Type: L8"; case "NOOP": return "200 OK"; case "OPTS": return "200 OK"; case "ALLO": return "202 Not needed"; case "ABOR": return "226 Nothing to stop";
                case "FEAT": return "211-Features\r\n UTF8\r\n MLST type*;size*;modify*;\r\n SIZE\r\n MDTM\r\n REST STREAM\r\n EPSV\r\n PASV\r\n AUTH TLS\r\n PBSZ\r\n PROT\r\n211 End";
                case "PBSZ": return "200 PBSZ=0"; case "PROT": if (!tls) return "503 AUTH first"; wrapped = arg.Equals("P", StringComparison.OrdinalIgnoreCase); return "200 OK";
                case "TYPE": return "200 OK"; case "MODE": return arg.Equals("S", StringComparison.OrdinalIgnoreCase) ? "200 OK" : "504 Only S"; case "STRU": return arg.Equals("F", StringComparison.OrdinalIgnoreCase) ? "200 OK" : "504 Only F";
                case "PWD" or "XPWD": return $"257 \"{at.Replace("\"", "\"\"")}\"";
                case "CWD" or "XCWD": { var v = Clean(at, arg); if (Real(v) is { } p && !Directory.Exists(p)) throw new DirectoryNotFoundException(); at = v; return "250 OK"; }
                case "CDUP" or "XCUP": at = Clean(at, ".."); return "250 OK";
                case "PASV":
                {
                    var mine = Mine(); if (mine.AddressFamily != AddressFamily.InterNetwork) return "425 Use EPSV"; var n = Listen(); var b = mine.GetAddressBytes(); return $"227 Ready ({b[0]},{b[1]},{b[2]},{b[3]},{n >> 8},{n & 255})";
                }
                case "EPSV": return arg.Equals("ALL", StringComparison.OrdinalIgnoreCase) ? "200 OK" : $"229 Ready (|||{Listen()}|)";
                case "PORT" or "EPRT": return "502 Use passive mode";
                case "LIST" or "NLST" or "MLSD":
                {
                    if (cmd != "MLSD" && arg.StartsWith('-')) arg = arg.IndexOf(' ') is > 0 and var sp ? arg[(sp + 1)..] : ""; var v = Clean(at, arg); var top = v == "/"; var l = Inside(v).ToList();
                    var t = new StringBuilder(); foreach (var f in l) try { var n = NameOf(f, top); t.Append(cmd == "NLST" ? n : cmd == "MLSD" ? $"{Facts(f)} {n}" : Unix(f, n)).Append("\r\n"); } catch (FileNotFoundException) { }
                    return await Send(async o => await o.WriteAsync(Utf.GetBytes(t.ToString()), ct), ct);
                }
                case "MLST": { var v = Clean(at, arg); var p = Real(v); FileSystemInfo? f = p is null ? null : Directory.Exists(p) ? new DirectoryInfo(p) : new FileInfo(p); if (f?.Exists == false) throw new FileNotFoundException(); return $"250-Here\r\n {(f is null ? "type=dir;" : Facts(f))} {v}\r\n250 End"; }
                case "SIZE": { var f = new FileInfo(Must(arg)); return f.Exists ? $"213 {f.Length}" : "550 Not found"; }
                case "MDTM": { var f = new FileInfo(Must(arg)); return f.Exists ? $"213 {f.LastWriteTimeUtc:yyyyMMddHHmmss}" : "550 Not found"; }
                case "REST": return long.TryParse(arg, out from) && from >= 0 ? $"350 From {from}" : "501 A number, please";
                case "RETR":
                {
                    var skip = from; from = 0; await using var f = new FileStream(Must(arg), FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 17, true); if (skip > f.Length) return "554 Past the end"; f.Position = skip; return await Send(o => f.CopyToAsync(o, 1 << 18, ct), ct);
                }
                case "STOR": return await Store(arg, ct);
                case "MKD" or "XMKD": { Need("add"); var p = Inner(arg); if (Path.Exists(p)) return "550 It's already there"; Directory.CreateDirectory(p); return $"257 \"{Clean(at, arg).Replace("\"", "\"\"")}\""; }
                case "DELE": { Need("full"); var p = Inner(arg); if (!File.Exists(p)) throw new FileNotFoundException(); await Task.Run(() => FileService.Recycle([p]), ct); return File.Exists(p) ? "550 It couldn't be deleted" : "250 In the Recycle Bin"; }
                case "RMD" or "XRMD": { Need("full"); var p = Inner(arg); if (!Directory.Exists(p)) throw new DirectoryNotFoundException(); if (Directory.EnumerateFileSystemEntries(p).Any()) return "550 It isn't empty"; Directory.Delete(p); return "250 OK"; }
                case "RNFR": { Need("full"); var p = Inner(arg); if (!Path.Exists(p)) throw new FileNotFoundException(); renaming = p; return "350 To what?"; }
                case "RNTO": { Need("full"); if (renaming is not { } a) return "503 RNFR first"; renaming = null; var b = Inner(arg); if (Path.Exists(b) && !a.Equals(b, StringComparison.OrdinalIgnoreCase)) return "550 It's already there"; if (Directory.Exists(a)) Directory.Move(a, b); else File.Move(a, b); return "250 OK"; }
                default: return "502 Universal doesn't do that";
            }
        }
        IPAddress Mine() { var a = ((IPEndPoint)c.Client.LocalEndPoint!).Address; return a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a; }
        int Listen() { data?.Stop(); data = new(Mine(), 0); data.Start(1); return ((IPEndPoint)data.LocalEndpoint).Port; }

        /// <summary>Opens the second connection that files and lists travel over. Only the device that asked for it may use it.</summary>
        async Task<string> Send(Func<Stream, Task> work, CancellationToken ct)
        {
            if (data is not { } d) return "425 PASV first"; data = null;
            try
            {
                await Say("150 Here it comes", ct); using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct); wait.CancelAfter(20_000); TcpClient t;
                try { t = await d.AcceptTcpClientAsync(wait.Token); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return "425 Nobody connected"; }
                using (t)
                {
                    var a = ((IPEndPoint)t.Client.RemoteEndPoint!).Address; if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4(); if (!a.Equals(who)) return "425 Wrong device";
                    if (!wrapped) { await work(t.GetStream()); t.Client.Shutdown(SocketShutdown.Send); }
                    else { await using var x = new SslStream(t.GetStream()); await x.AuthenticateAsServerAsync(s.Cert(), false, false); await work(x); try { await x.ShutdownAsync(); } catch (IOException) { } } // after an upload the device may be gone already
                }
                return "226 Done";
            }
            finally { d.Stop(); }
        }
        /// <summary>Written under another name first, so a dropped connection never leaves half a game that looks whole.</summary>
        async Task<string> Store(string arg, CancellationToken ct)
        {
            Need("add"); if (from > 0) { from = 0; return "504 Start from the beginning"; } var p = Inner(arg); if (Directory.Exists(p)) return "550 There's a folder with that name"; if (File.Exists(p) && r.Access != "full") return "550 It's already there, and this connection may not replace it"; var part = p + Part; var ok = false;
            try
            {
                string say; await using (var f = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 17, true)) say = await Send(i => i.CopyToAsync(f, 1 << 18, ct), ct);
                if (say[0] != '2') return say; File.Move(part, p, true); ok = true; s.Received?.Invoke(p); return say;
            }
            finally { if (!ok) try { File.Delete(part); } catch (IOException) { } }
        }
    }
}
