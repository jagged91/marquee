using System.IO;
using Summa.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Summa.Shell;

/// <summary>What Windows says is playing: Spotify, a browser, a podcast app, anything that shows up on its own media controls.</summary>
internal sealed class NowPlaying(Action<object?> tell)
{
    GlobalSystemMediaTransportControlsSessionManager? all; GlobalSystemMediaTransportControlsSession? on; string last = "", picFor = ""; string? pic; int busy, again;
    public object? Now { get; private set; }
    /// <summary>What Windows calls the program that plays.</summary>
    public string? App => on?.SourceAppUserModelId;

    public async Task Start()
    {
        try { all = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); all.CurrentSessionChanged += (_, _) => _ = Look(); all.SessionsChanged += (_, _) => _ = Look(); await Look(); }
        catch (Exception e) { Log.Warn("media: " + e.Message); }
    }
    /// <summary>Our own music and launch videos play in a web view, which Windows lists too.</summary>
    static bool Ours(string app) => app.Contains("webview2", StringComparison.OrdinalIgnoreCase) || app.StartsWith("Summa", StringComparison.OrdinalIgnoreCase) || Paths.Former.Any(n => app.StartsWith(n, StringComparison.OrdinalIgnoreCase));

    async Task Look()
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) { again = 1; return; } // events arrive in bursts
        try
        {
            do
            {
                again = 0; var l = all!.GetSessions().Where(s => !Ours(s.SourceAppUserModelId)).ToList();
                bool Plays(GlobalSystemMediaTransportControlsSession s) => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var id = all.GetCurrentSession()?.SourceAppUserModelId;
                var s = l.FirstOrDefault(Plays) ?? l.FirstOrDefault(x => x.SourceAppUserModelId == on?.SourceAppUserModelId) ?? l.FirstOrDefault(x => x.SourceAppUserModelId == id) ?? l.FirstOrDefault();
                if (!ReferenceEquals(s, on)) { if (on != null) { on.MediaPropertiesChanged -= Changed; on.PlaybackInfoChanged -= Changed2; } on = s; if (s != null) { s.MediaPropertiesChanged += Changed; s.PlaybackInfoChanged += Changed2; } }
                await Tell(s);
            } while (again == 1);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException) { Log.Warn("media: " + e.Message); } // the player closed while we asked
        finally { busy = 0; }
    }
    void Changed(object s, object a) => _ = Look();
    void Changed2(object s, object a) => _ = Look();

    async Task Tell(GlobalSystemMediaTransportControlsSession? s)
    {
        object? now = null; var sign = "";
        if (s != null)
        {
            var m = await s.TryGetMediaPropertiesAsync(); var p = s.GetPlaybackInfo(); var c = p?.Controls;
            if (m?.Title is { Length: > 0 } title)
            {
                var key = Util.Hash(s.SourceAppUserModelId + "|" + title + "|" + m.Artist + "|" + m.AlbumTitle);
                if (picFor != key || pic is null) { pic = await Picture(m.Thumbnail, key); picFor = key; }
                var plays = p?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                now = new { title, artist = m.Artist is { Length: > 0 } a ? a : null, app = Named(s.SourceAppUserModelId), plays, next = c?.IsNextEnabled == true, prev = c?.IsPreviousEnabled == true, toggle = c?.IsPlayPauseToggleEnabled == true || c?.IsPauseEnabled == true || c?.IsPlayEnabled == true, pic };
                sign = $"{key}{plays}{c?.IsNextEnabled}{c?.IsPreviousEnabled}{pic}";
            }
        }
        if (sign == last) return; last = sign; Now = now; tell(now);
    }

    static async Task<string?> Picture(IRandomAccessStreamReference? r, string key)
    {
        if (r is null) return null;
        try
        {
            using var s = await r.OpenReadAsync(); if (s.Size is 0 or > 12_000_000) return null; var b = new byte[s.Size]; using var d = new DataReader(s); await d.LoadAsync((uint)s.Size); d.ReadBytes(b);
            var dir = Path.Combine(Paths.Art, "playing"); Directory.CreateDirectory(dir);
            // Only the last few are worth keeping.
            foreach (var f in new DirectoryInfo(dir).GetFiles().OrderByDescending(f => f.LastWriteTime).Skip(8)) try { f.Delete(); } catch (IOException) { }
            var ext = b is [0x89, ..] ? "png" : "jpg"; await File.WriteAllBytesAsync(Path.Combine(dir, $"{key}.{ext}"), b); return $"playing/{key}.{ext}";
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>"SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify.exe" and "308046B0AF4A39CB" as people know them.</summary>
    internal static string Named(string id)
    {
        foreach (var (k, v) in new[] { ("spotify", "Spotify"), ("msedge", "Edge"), ("chrome", "Chrome"), ("308046B0AF4A39CB", "Firefox"), ("firefox", "Firefox"), ("zunemusic", "Media Player"), ("applemusic", "Apple Music"), ("itunes", "iTunes"), ("tidal", "TIDAL"), ("deezer", "Deezer"), ("vlc", "VLC"), ("foobar", "foobar2000"), ("brave", "Brave"), ("opera", "Opera"), ("discord", "Discord"), ("youtube", "YouTube Music"), ("plex", "Plex"), ("amazonmusic", "Amazon Music"), ("musicbee", "MusicBee") })
            if (id.Contains(k, StringComparison.OrdinalIgnoreCase)) return v;
        var n = id.Contains('!') ? id[(id.IndexOf('!') + 1)..] : Path.GetFileNameWithoutExtension(id); if (n is "App" or "") n = id.Split('_')[0].Split('.')[^1]; return n;
    }

    public async Task Do(string what)
    {
        var s = on ?? throw new IOException("Nothing is playing.");
        var ok = what switch { "toggle" => await s.TryTogglePlayPauseAsync(), "next" => await s.TrySkipNextAsync(), "prev" => await s.TrySkipPreviousAsync(), _ => false };
        if (!ok) throw new IOException("The player didn't answer.");
    }
}
