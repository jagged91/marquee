using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Universal.Core;
using Universal.Library;

namespace Universal.Shell;

/// <summary>
/// Remote play. Universal runs its own copy of whichever Moonlight host is installed (Vibepollo, Vibeshine, Apollo or Sunshine), with its own
/// name, ports, app list and paired devices, only while Universal is open. In Moonlight it's a computer called "Universal". A host the player
/// already uses keeps running beside it, and nothing in its folder is read or changed.
/// </summary>
internal sealed class RemotePlay(Settings settings, LibraryService lib, ArtService art) : IDisposable
{
    internal sealed record Engine(string Name, string Exe, string? Service, bool Headless) { public bool CanHeadless => Name != "Sunshine"; }
    internal sealed record Device(string Name, int Width, int Height, int Fps, string? Game);
    static string Root => Path.Combine(Paths.Data, "remote");
    /// <summary>Sunshine writes host.log. Vibepollo starts a new dated file in a logs folder each time.</summary>
    internal static string? LogIn(string root)
    {
        try { return new[] { new FileInfo(Path.Combine(root, "host.log")) }.Where(f => f.Exists).Concat(new DirectoryInfo(Path.Combine(root, "logs")) is { Exists: true } d ? d.GetFiles("host-*.log") : []).OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal).FirstOrDefault()?.FullName; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    public event Action? Changed;
    public string State { get; private set; } = "off"; public string? Error { get; private set; }
    public Device? Streaming { get; private set; } public bool Connected { get; private set; }
    Engine? engine; Process? host; HttpClient? http; Timer? watch; nint job; int port, falls; readonly SemaphoreSlim gate = new(1); readonly ScreenWaker waker = new(() => LogIn(Root));

    // ---------- which host ----------
    public static readonly string[] Hosts = ["Nonary/Vibepollo", "LizardByte/Sunshine"];
    static readonly string[] Names = ["Vibepollo", "Vibeshine", "Apollo", "Sunshine"];
    internal static Engine? Find()
    {
        var shown = new List<string>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            try { using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view); using var k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"); foreach (var n in k?.GetSubKeyNames() ?? []) { using var s = k!.OpenSubKey(n); if (s?.GetValue("DisplayName") is string d) shown.Add(d); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        var headless = VirtualScreen();
        foreach (var svc in new[] { "ApolloService", "SunshineService" })
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + svc); if (k?.GetValue("ImagePath") is not string path || Home(path) is not { } exe) continue;
            var name = Names.FirstOrDefault(n => shown.Any(d => d.StartsWith(n, StringComparison.OrdinalIgnoreCase)) && (svc == "ApolloService") == (n is "Vibepollo" or "Apollo")) ?? (svc == "ApolloService" ? "Apollo" : "Sunshine");
            return new(name, exe, svc, name != "Sunshine" && headless);
        }
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var n in Names) if (Path.Combine(pf, n, "sunshine.exe") is var f && File.Exists(f)) return new(n, f, null, n != "Sunshine" && headless);
        return null;
    }
    /// <summary>What Windows' list of programs says. A setup can leave two entries, and the one under the program's own name is the one it keeps right.</summary>
    internal static string? VersionOf(string name)
    {
        var l = new List<(string Key, string Version)>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            try { using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view); using var k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"); foreach (var n in k?.GetSubKeyNames() ?? []) { using var s = k!.OpenSubKey(n); if (s?.GetValue("DisplayName") is string d && d.StartsWith(name, StringComparison.OrdinalIgnoreCase) && s.GetValue("DisplayVersion") is string v) l.Add((n, v)); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return l.OrderBy(x => x.Key.StartsWith('{')).Select(x => x.Version).FirstOrDefault();
    }
    /// <summary>The service program sits in a tools folder beside the host itself.</summary>
    static string? Home(string image)
    {
        var p = Environment.ExpandEnvironmentVariables(image.StartsWith('"') ? image[1..].Split('"')[0] : Regex.Match(image, @"^.*?\.exe", RegexOptions.IgnoreCase).Value);
        for (var d = Path.GetDirectoryName(p); d != null && d.Length > 3; d = Path.GetDirectoryName(d)) if (File.Exists(Path.Combine(d, "sunshine.exe"))) return Path.Combine(d, "sunshine.exe");
        return null;
    }
    /// <summary>The screen driver that any program may use. Vibepollo's newer one only answers to its own Windows service.</summary>
    static bool VirtualScreen()
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\ROOT"); if (root is null) return false;
            foreach (var c in root.GetSubKeyNames()) { using var k = root.OpenSubKey(c); foreach (var i in k?.GetSubKeyNames() ?? []) { using var x = k!.OpenSubKey(i); if (x?.GetValue("HardwareID") is string[] ids && ids.Any(h => h.Contains("sudovda", StringComparison.OrdinalIgnoreCase))) return true; } }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return false;
    }

    // ---------- on and off ----------
    public async Task Apply() { if (settings.RemotePlay) await Start(); else await Stop(); }
    public async Task Restart() { await Stop(); await Apply(); }
    public async Task Start()
    {
        await gate.WaitAsync();
        try
        {
            if (host is { HasExited: false }) return; if (Paths.Testing && Environment.GetEnvironmentVariable("UNIVERSAL_TEST_REMOTE") != "1") return;
            engine = await Task.Run(Find); if (engine is null) { Set("missing"); return; }
            Set("starting"); port = Port(Paths.Testing ? 48689 : 48489); var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)); await Task.Run(() => Write(engine, port, secret)); http?.Dispose(); http = Client(port, secret);
            host = Process.Start(new ProcessStartInfo(engine.Exe) { ArgumentList = { Path.Combine(Root, "host.conf") }, WorkingDirectory = Path.GetDirectoryName(engine.Exe), UseShellExecute = false, CreateNoWindow = true }) ?? throw new IOException("The streaming host didn't start.");
            Tie(host); var mine = host; mine.EnableRaisingEvents = true; mine.Exited += (_, _) => { if (host == mine) _ = Fell(); }; Log.Info($"remote play: {engine.Name} on port {port}, own screen {engine.Headless}");
            for (var i = 0; i < 40 && !mine.HasExited; i++) { await Task.Delay(500); try { await http.GetAsync("api/apps"); Set("ready"); break; } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { } }
            if (State != "ready" && !mine.HasExited) Set("failed", "The streaming host started but doesn't answer.");
            watch?.Dispose(); watch = new(_ => Look(), null, 2000, 2000); if (engine.Headless) waker.Start();
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { Log.Error("remote play", e); Set("failed", e.Message); }
        finally { gate.Release(); }
    }
    public async Task Stop()
    {
        await gate.WaitAsync(); try { var p = host; host = null; waker.Stop(); watch?.Dispose(); watch = null; Streaming = null; Connected = false; if (p != null) await Task.Run(() => End(p)); falls = 0; Set("off"); } finally { gate.Release(); }
    }
    /// <summary>It went away without being asked to.</summary>
    async Task Fell()
    {
        host = null; Streaming = null; Connected = false; var why = Worst(); Log.Warn("remote play: the host stopped. " + why);
        if (++falls <= 3 && settings.RemotePlay) { Set("starting"); await Task.Delay(falls * 3000); await Start(); } else Set("failed", why.Length > 0 ? why : "The streaming host keeps closing.");
    }
    void Set(string s, string? error = null) { State = s; Error = error; Changed?.Invoke(); }
    /// <summary>Asks first, so the host can put the screens back the way they were.</summary>
    static void End(Process p)
    {
        try
        {
            if (p.HasExited) return;
            if (AttachConsole((uint)p.Id)) { SetConsoleCtrlHandler(0, true); GenerateConsoleCtrlEvent(0, 0); p.WaitForExit(6000); FreeConsole(); SetConsoleCtrlHandler(0, false); }
            if (!p.HasExited) { p.Kill(); p.WaitForExit(2000); }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } finally { p.Dispose(); }
    }
    /// <summary>If Universal is ever killed, Windows ends the host with it. What the host itself started is left to finish, because that puts screens back.</summary>
    void Tie(Process p)
    {
        if (job == 0) { job = CreateJobObjectW(0, null); var info = new byte[144]; BitConverter.TryWriteBytes(info.AsSpan(16), 0x2000 | 0x1000); SetInformationJobObject(job, 9, info, info.Length); }
        try { AssignProcessToJobObject(job, p.Handle); } catch (InvalidOperationException) { }
    }

    // ---------- its settings ----------
    static int Port(int first)
    {
        var used = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port).ToHashSet(); for (var p = first; p < first + 1000; p += 100) if (new[] { -5, 0, 1, 21 }.All(o => !used.Contains(p + o))) return p; return first;
    }
    /// <summary>One file for every host. Each reads the lines it knows and ignores the rest.</summary>
    internal static string Conf(string root, string name, int port, bool headless, bool alone)
    {
        var d = root.Replace('\\', '/');
        var l = new List<string>
        {
            "sunshine_name = " + name, "port = " + port, $"file_apps = {d}/apps.json", $"file_state = {d}/state.json", $"vibeshine_file_state = {d}/more.json", $"credentials_file = {d}/login.json", $"log_path = {d}/host.log", $"pkey = {d}/key.pem", $"cert = {d}/cert.pem",
            "origin_web_ui_allowed = pc", "upnp = disabled", "system_tray = disabled", "min_log_level = info", "dd_use_sunshine_virtual_display_driver = false", "notify_pre_releases = disabled", "update_check_interval = 0",
            "dd_resolution_option = auto", "dd_refresh_rate_option = auto", "dd_hdr_option = auto", "dd_config_revert_on_disconnect = enabled",
        };
        // Sunshine changes the real screen to the device's size and puts it back. The others make a screen of exactly that size for the device.
        if (!headless) l.AddRange(["dd_configuration_option = " + (Paths.Testing ? "disabled" : "ensure_active"), "headless_mode = disabled", "virtual_display_mode = disabled"]); else l.AddRange(["headless_mode = enabled", "virtual_display_mode = per_client", "virtual_display_layout = " + (alone ? "exclusive" : "extended_primary_isolated")]);
        return string.Join("\n", l) + "\n";
    }
    internal static object App(string name, string image, string? id, bool headless, string exe, string dataArg)
    {
        string Run(string what) => $"\"{exe}\" {dataArg}--stream {what}{(id is null ? "" : " --start " + id)}";
        return new Dictionary<string, object> { ["name"] = name, ["image-path"] = image, ["uuid"] = new Guid(MD5.HashData(Encoding.UTF8.GetBytes("universal:" + (id ?? "home")))).ToString().ToUpperInvariant(), ["virtual-display"] = headless, ["prep-cmd"] = new[] { new Dictionary<string, object> { ["do"] = Run("on"), ["undo"] = Run("off"), ["elevated"] = false } } };
    }
    void Write(Engine e, int port, string secret)
    {
        Directory.CreateDirectory(Path.Combine(Root, "art")); var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        File.WriteAllText(Path.Combine(Root, "host.conf"), Conf(Root, settings.RemoteName is { Length: > 0 } n ? n : "Universal", port, e.Headless, settings.RemoteAlone));
        // Only this run of Universal knows the password, and only this PC may use it.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(secret + salt)); Array.Reverse(hash); Json.Save(Path.Combine(Root, "login.json"), new { username = "universal", salt, password = Convert.ToHexString(hash) });
        var apps = new List<object> { App("Universal", Path.Combine(Paths.App, "ui", "moonlight.png"), null, e.Headless, Paths.Exe, Paths.DataArg) };
        if (settings.RemoteGames)
            foreach (var g in lib.All.Where(x => x.Installed && !x.Hidden && Kind.Playable(x.EffectiveKind) && (x.Favorite || x.LastPlayed != null)).OrderByDescending(x => x.Favorite).ThenByDescending(x => x.LastPlayed).Take(24)) apps.Add(App(g.CustomName ?? g.Name, Picture(g), g.Id, e.Headless, Paths.Exe, Paths.DataArg));
        Json.Save(Path.Combine(Root, "apps.json"), new { env = new { }, apps });
        foreach (var old in new[] { Path.Combine(Root, "host.log") }.Concat(Directory.Exists(Path.Combine(Root, "logs")) ? Directory.GetFiles(Path.Combine(Root, "logs"), "host-*.log") : [])) try { File.Delete(old); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
    /// <summary>Moonlight only takes PNG covers.</summary>
    string Picture(Entry e)
    {
        var plain = Path.Combine(Paths.App, "ui", "moonlight.png"); if (art.Get(e.Id)?.Cover is not { } c) return plain; var from = Path.Combine(Paths.Art, c.Replace('/', '\\')); if (!File.Exists(from)) return plain; var to = Path.Combine(Root, "art", e.Id + ".png");
        try
        {
            if (File.Exists(to) && File.GetLastWriteTimeUtc(to) >= File.GetLastWriteTimeUtc(from)) return to; using var i = File.OpenRead(from); var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapDecoder.Create(i, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0]));
            using var o = File.Create(to); enc.Save(o); return to;
        }
        catch (Exception x) when (x is IOException or NotSupportedException or FileFormatException or ArgumentException or COMException) { return plain; }
    }

    // ---------- devices ----------
    static HttpClient Client(int port, string secret)
    {
        // The host makes its own certificate. This only ever talks to this PC.
        var c = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true, UseProxy = false }) { BaseAddress = new Uri($"https://127.0.0.1:{port + 1}/"), Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("universal:" + secret))); return c;
    }
    async Task<JsonElement> Ask(HttpMethod m, string path, object? body = null)
    {
        if (http is null || State != "ready") throw new IOException("Remote play isn't on.");
        try { using var q = new HttpRequestMessage(m, path); if (body != null) q.Content = new StringContent(JsonSerializer.Serialize(body), new System.Net.Http.Headers.MediaTypeHeaderValue("application/json")); using var r = await http.SendAsync(q); r.EnsureSuccessStatusCode(); return await r.Content.ReadFromJsonAsync<JsonElement>(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { throw new IOException("The streaming host didn't answer.", e); }
    }
    static bool Yes(JsonElement j) => j.TryGetProperty("status", out var s) && (s.ValueKind == JsonValueKind.True || s.ValueKind == JsonValueKind.String && s.GetString() == "true");
    static string Text(JsonElement j, string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    public async Task<List<object>> Devices() { var j = await Ask(HttpMethod.Get, "api/clients/list"); return j.TryGetProperty("named_certs", out var l) && l.ValueKind == JsonValueKind.Array ? [.. l.EnumerateArray().Select(x => (object)new { id = Text(x, "uuid"), name = Text(x, "name") })] : []; }
    /// <summary>Vibepollo lets a new device look but not start or control anything. Playing needs both. Its clipboard, file and command rights stay off.</summary>
    internal const uint Play = 0x7001F00;
    async Task Allow()
    {
        var j = await Ask(HttpMethod.Get, "api/clients/list"); if (!j.TryGetProperty("named_certs", out var l) || l.ValueKind != JsonValueKind.Array) return;
        foreach (var x in l.EnumerateArray()) if (Lacks(x) is { } has) await Ask(HttpMethod.Post, "api/clients/update", new { uuid = Text(x, "uuid"), name = Text(x, "name"), perm = has | Play });
    }
    /// <summary>What the device may do now, if that isn't enough to play. Sunshine has no such rights.</summary>
    internal static uint? Lacks(JsonElement device) => device.TryGetProperty("perm", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetUInt32(out var has) && (has & Play) != Play ? has : null;
    public Task Forget(string id) => Ask(HttpMethod.Post, "api/clients/unpair", new { uuid = id });
    /// <summary>Newer Sunshine lists who is waiting. The others take the number for whoever asked last.</summary>
    async Task<(string Id, string Name)?> Waiting() { try { var j = await Ask(HttpMethod.Get, "api/pin"); return j.TryGetProperty("pairings", out var l) && l.ValueKind == JsonValueKind.Array && l.GetArrayLength() > 0 && l[l.GetArrayLength() - 1] is var x ? (Text(x, "id"), Text(x, "name")) : null; } catch (IOException) { return null; } }
    public async Task Pair(string pin, string? name)
    {
        if (!Regex.IsMatch(pin, "^[0-9]{4}$")) throw new IOException("The PIN is four digits."); name = string.IsNullOrWhiteSpace(name) ? "Device" : name.Trim(); var w = await Waiting(); var had = (await Devices()).Count;
        var r = await Ask(HttpMethod.Post, "api/pin", w is { } x ? new { pairing_id = x.Id, pin, name } : new { pin, name });
        if (!Yes(r)) throw new IOException("No device is waiting. Choose this PC in Moonlight first.");
        // The host says yes to any number. Only the device can tell whether it was right, and then it turns up in the list.
        for (var i = 0; i < 24; i++) { await Task.Delay(250); if ((await Devices()).Count > had) { await Allow(); return; } }
        // Sunshine keeps a failed try around and trips over it at the next one, so it starts afresh.
        if (!Connected) await Restart(); throw new IOException("That didn't match. Try again in Moonlight and type the new PIN.");
    }

    // ---------- while streaming ----------
    /// <summary>The host runs Universal.exe with these set when a device picks something, and again when it's done.</summary>
    public static string? Command(string[] args, Func<string, string?> env)
    {
        var i = Array.IndexOf(args, "--stream"); if (i < 0 || i + 1 >= args.Length || args[i + 1] is not ("on" or "off")) return null; var s = Array.IndexOf(args, "--start"); var id = s >= 0 && s + 1 < args.Length && Regex.IsMatch(args[s + 1], "^[0-9a-f]{16}$") ? args[s + 1] : "-";
        int N(string a, string b) => double.TryParse(env(a) ?? env(b), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and < 20000 ? (int)Math.Round(n) : 0; var name = env("SUNSHINE_CLIENT_NAME") ?? env("APOLLO_CLIENT_NAME") ?? ""; if (name.Length > 60) name = name[..60];
        return $"stream {args[i + 1]} {id} {N("SUNSHINE_CLIENT_WIDTH", "APOLLO_CLIENT_WIDTH")} {N("SUNSHINE_CLIENT_HEIGHT", "APOLLO_CLIENT_HEIGHT")} {N("SUNSHINE_CLIENT_FPS", "APOLLO_CLIENT_FPS")} {Convert.ToBase64String(Encoding.UTF8.GetBytes(name))}";
    }
    public static (bool On, Device Who)? Read(string command)
    {
        var t = command.Split(' '); if (t.Length < 6 || t[0] != "stream") return null; string name; try { name = t.Length > 6 ? Encoding.UTF8.GetString(Convert.FromBase64String(t[6])) : ""; } catch (FormatException) { name = ""; }
        return (t[1] == "on", new(name, int.TryParse(t[3], out var w) ? w : 0, int.TryParse(t[4], out var h) ? h : 0, int.TryParse(t[5], out var f) ? f : 0, t[2] == "-" ? null : t[2]));
    }
    public void Began(Device d) { Streaming = d; Connected = true; Log.Info($"remote play: a device connected at {d.Width}x{d.Height}@{d.Fps}"); Changed?.Invoke(); }
    public Device? Finished() { var d = Streaming; Streaming = null; Connected = false; Log.Info("remote play: finished"); Changed?.Invoke(); return d; }
    long read; string? reading;
    /// <summary>A device can drop out without ending what it was playing. The host's own log says when.</summary>
    void Look()
    {
        try
        {
            if (LogIn(Root) is not { } file) return; if (file != reading) { reading = file; read = 0; }
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (f.Length < read) read = 0; f.Position = read; var text = new StreamReader(f).ReadToEnd(); read = f.Length;
            int on = text.LastIndexOf("CLIENT CONNECTED", StringComparison.Ordinal), off = text.LastIndexOf("CLIENT DISCONNECTED", StringComparison.Ordinal); if (on < 0 && off < 0) return; var now = on > off; if (now != Connected) { Connected = now; Changed?.Invoke(); }
        }
        catch (IOException) { }
    }
    static string Worst() { if (LogIn(Root) is not { } file) return ""; try { using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return new StreamReader(f).ReadToEnd().Split('\n').LastOrDefault(l => l.Contains("Fatal:"))?.Split("Fatal:")[^1].Trim() ?? ""; } catch (IOException) { return ""; } }

    public async Task<object> Status()
    {
        var e = await Task.Run(Find); var svc = e?.Service is { } n && Process.GetProcessesByName("sunshinesvc").Length > 0;
        return new { on = settings.RemotePlay, state = settings.RemotePlay && e is null ? "missing" : State, error = Error, host = e is null ? null : new { e.Name, e.Headless, e.CanHeadless, own = svc }, port, streaming = Streaming, connected = Connected, name = settings.RemoteName, games = settings.RemoteGames, alone = settings.RemoteAlone, devices = State == "ready" ? await Devices() : [] };
    }
    public object Brief => new { state = State, streaming = Streaming, connected = Connected };

    public void Dispose() { waker.Dispose(); watch?.Dispose(); var p = host; host = null; if (p != null) End(p); http?.Dispose(); if (job != 0) CloseHandle(job); }

    [DllImport("kernel32")] static extern bool AttachConsole(uint pid);
    [DllImport("kernel32")] static extern bool FreeConsole();
    [DllImport("kernel32")] static extern bool SetConsoleCtrlHandler(nint handler, bool add);
    [DllImport("kernel32")] static extern bool GenerateConsoleCtrlEvent(uint ev, uint group);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint CreateJobObjectW(nint attr, string? name);
    [DllImport("kernel32")] static extern bool SetInformationJobObject(nint job, int kind, byte[] info, int len);
    [DllImport("kernel32")] static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
}
