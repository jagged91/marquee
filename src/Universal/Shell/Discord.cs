using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Universal.Core;

namespace Universal.Shell;

/// <summary>Shows the game being played as the player's Discord status, by talking to the Discord app on this PC. Off until the player turns it on.</summary>
internal sealed class Discord(Settings settings) : IDisposable
{
    /// <summary>Universal's own Discord application. Its name is what friends see after "Playing".</summary>
    internal const string App = "";
    /// <summary>Tests talk to a stand-in, never to the player's own Discord.</summary>
    static string? Pipe => Environment.GetEnvironmentVariable("UNIVERSAL_TEST_DISCORD") is { Length: > 0 } t ? t : Paths.Testing ? null : "discord-ipc-";

    public record Playing(string Name, string? Where, DateTime Since, string? Picture);
    readonly SemaphoreSlim gate = new(1); NamedPipeClientStream? pipe; string? joined; Playing? now; Timer? retry;
    public string? Trouble { get; private set; } public bool Connected => pipe?.IsConnected == true;
    string Id => settings.DiscordApp is { Length: > 0 } own ? own : App;
    public bool Ready => Id.Length > 0;

    /// <summary>Null when nothing is being played, or the game speaks to Discord itself.</summary>
    public void Set(Playing? p) { now = p; _ = Send(); }
    /// <summary>After the setting changes.</summary>
    public Task Refresh() => Send();

    async Task Send()
    {
        await gate.WaitAsync();
        try
        {
            retry?.Dispose(); retry = null;
            if (!settings.DiscordStatus || !Ready || now is null) { if (Connected) await Tell(null); Drop(); Trouble = null; return; }
            if (joined != Id) Drop();
            if (!Connected && !await Join()) { retry = new(_ => _ = Send(), null, 30_000, Timeout.Infinite); return; } // Discord may be opened later
            await Tell(now);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or JsonException or UnauthorizedAccessException or InvalidOperationException) { Log.Warn("discord: " + e.Message); Trouble ??= "Discord stopped answering."; Drop(); }
        finally { gate.Release(); }
    }

    async Task<bool> Join()
    {
        if (Pipe is not { } name) return false;
        for (var i = 0; i < 10; i++)
        {
            var p = new NamedPipeClientStream(".", name + i, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await p.ConnectAsync(120); } catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { p.Dispose(); continue; }
            pipe = p; await Write(0, new { v = 1, client_id = Id }); var (op, body) = await Read();
            if (op == 1) { joined = Id; Trouble = null; return true; }
            Trouble = body.TryGetProperty("message", out var m) ? m.GetString() : "Discord didn't accept the application ID."; Log.Warn("discord: " + Trouble); Drop(); return false;
        }
        Trouble = "Discord isn't open."; return false;
    }

    async Task Tell(Playing? p)
    {
        await Write(1, new { cmd = "SET_ACTIVITY", nonce = Guid.NewGuid().ToString(), args = new { pid = Environment.ProcessId, activity = p is null ? null : Activity(p) } });
        var (_, r) = await Read(); if (r.TryGetProperty("evt", out var e) && e.ValueKind == JsonValueKind.String && e.GetString() == "ERROR") { Trouble = r.TryGetProperty("data", out var d) && d.TryGetProperty("message", out var m) ? m.GetString() : "Discord refused the status."; Log.Warn("discord: " + Trouble); } else Trouble = null;
    }
    internal static Dictionary<string, object> Activity(Playing p)
    {
        // Discord turns down text shorter than two letters or longer than 128.
        static string Fit(string s) => s.Length < 2 ? s + " " : s.Length > 128 ? s[..127] + "…" : s;
        var a = new Dictionary<string, object> { ["type"] = 0, ["details"] = Fit(p.Name), ["status_display_type"] = 2, ["timestamps"] = new { start = new DateTimeOffset(p.Since).ToUnixTimeMilliseconds() } };
        if (p.Where is { Length: > 0 } w) a["state"] = Fit(w); if (p.Picture is { } u) a["assets"] = new { large_image = u, large_text = Fit(p.Name) };
        return a;
    }

    async Task Write(int op, object o)
    {
        var b = JsonSerializer.SerializeToUtf8Bytes(o, Plain); var m = new byte[8 + b.Length]; BinaryPrimitives.WriteInt32LittleEndian(m, op); BinaryPrimitives.WriteInt32LittleEndian(m.AsSpan(4), b.Length); b.CopyTo(m, 8);
        using var t = new CancellationTokenSource(4000); await pipe!.WriteAsync(m, t.Token);
    }
    static readonly JsonSerializerOptions Plain = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    async Task<(int, JsonElement)> Read()
    {
        using var t = new CancellationTokenSource(6000);
        while (true)
        {
            var h = new byte[8]; await pipe!.ReadExactlyAsync(h, t.Token); var op = BinaryPrimitives.ReadInt32LittleEndian(h); var n = BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(4)); if (n is < 0 or > 1 << 20) throw new IOException("odd answer");
            var b = new byte[n]; await pipe.ReadExactlyAsync(b, t.Token); if (op == 3) { await pipe.WriteAsync((byte[])[4, 0, 0, 0, .. h[4..], .. b], t.Token); continue; } // a ping
            return (op, n == 0 ? default : JsonSerializer.Deserialize<JsonElement>(Encoding.UTF8.GetString(b)));
        }
    }
    void Drop() { pipe?.Dispose(); pipe = null; joined = null; }
    public void Dispose() { retry?.Dispose(); Drop(); } // Discord clears the status when the pipe closes
}
