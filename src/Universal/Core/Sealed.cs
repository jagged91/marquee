using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Universal.Core;

/// <summary>A string kept on disk in a form only this Windows account can read.</summary>
public sealed class Sealed : JsonConverter<string>
{
    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public nint Data; }
    [DllImport("crypt32", SetLastError = true)] static extern bool CryptProtectData(ref Blob i, nint name, nint extra, nint r, nint prompt, int flags, out Blob o);
    [DllImport("crypt32", SetLastError = true)] static extern bool CryptUnprotectData(ref Blob i, nint name, nint extra, nint r, nint prompt, int flags, out Blob o);
    [DllImport("kernel32")] static extern nint LocalFree(nint p);
    const string Mark = "sealed:"; const int NoPrompts = 1;

    static byte[]? Turn(byte[] b, bool close)
    {
        var h = GCHandle.Alloc(b, GCHandleType.Pinned);
        try
        {
            var i = new Blob { Size = b.Length, Data = h.AddrOfPinnedObject() };
            if (!(close ? CryptProtectData(ref i, 0, 0, 0, 0, NoPrompts, out var o) : CryptUnprotectData(ref i, 0, 0, 0, 0, NoPrompts, out o))) return null;
            var r = new byte[o.Size]; Marshal.Copy(o.Data, r, 0, o.Size); LocalFree(o.Data); return r;
        }
        finally { h.Free(); }
    }
    public override string? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.GetString() is not { Length: > 0 } s) return null;
        if (!s.StartsWith(Mark)) return s;
        // Settings brought from another PC can't be opened here: the player types the key again.
        try { return Turn(Convert.FromBase64String(s[Mark.Length..]), false) is { } b ? Encoding.UTF8.GetString(b) : null; } catch (FormatException) { return null; }
    }
    public override void Write(Utf8JsonWriter w, string v, JsonSerializerOptions o) { if (Turn(Encoding.UTF8.GetBytes(v), true) is { } b) w.WriteStringValue(Mark + Convert.ToBase64String(b)); else w.WriteNullValue(); }
}
