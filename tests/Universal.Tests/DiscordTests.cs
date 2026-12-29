using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Universal.Core;
using Universal.Shell;
using Xunit;

namespace Universal.Tests;

public class DiscordTests
{
    [Fact]
    public async Task Says_what_is_playing_to_a_stand_in()
    {
        var name = "universal-test-" + Guid.NewGuid().ToString("n") + "-"; Environment.SetEnvironmentVariable("UNIVERSAL_TEST_DISCORD", name);
        using var server = new NamedPipeServerStream(name + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous); using var stop = new CancellationTokenSource(10000);
        async Task<JsonElement> Read() { var h = new byte[8]; await server.ReadExactlyAsync(h, stop.Token); var b = new byte[BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(4))]; await server.ReadExactlyAsync(b, stop.Token); return JsonSerializer.Deserialize<JsonElement>(b); }
        async Task Write(string s) { var b = Encoding.UTF8.GetBytes(s); var m = new byte[8 + b.Length]; m[0] = 1; BinaryPrimitives.WriteInt32LittleEndian(m.AsSpan(4), b.Length); b.CopyTo(m, 8); await server.WriteAsync(m, stop.Token); }
        using var d = new Discord(new Settings { DiscordStatus = true, DiscordApp = "123" }); d.Set(new("Wave Race 64", "Nintendo 64", DateTime.Now, null));
        await server.WaitForConnectionAsync(stop.Token); Assert.Equal("123", (await Read()).GetProperty("client_id").GetString()); await Write("{\"evt\":\"READY\"}");
        var a = (await Read()).GetProperty("args").GetProperty("activity"); await Write("{\"evt\":null}"); Assert.Equal("Wave Race 64", a.GetProperty("details").GetString()); Assert.Equal("Nintendo 64", a.GetProperty("state").GetString());
        d.Set(null); Assert.False((await Read()).GetProperty("args").TryGetProperty("activity", out _)); await Write("{\"evt\":null}");
    }
    [Theory]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("308046B0AF4A39CB", "Firefox")]
    [InlineData("SomePlayer.exe", "SomePlayer")]
    public void Players_have_the_names_people_know(string id, string name) => Assert.Equal(name, NowPlaying.Named(id));
}
