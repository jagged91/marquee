using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Universal.Core;

/// <summary>Who signed a program, checked by Windows itself.</summary>
internal static class Signature
{
    [StructLayout(LayoutKind.Sequential)] struct FileInfo { public int Size; [MarshalAs(UnmanagedType.LPWStr)] public string Path; public nint File, Known; }
    [StructLayout(LayoutKind.Sequential)] struct Data { public int Size; public nint Policy, Sip; public uint Ui, Revocation, Choice; public nint File; public uint Action; public nint State, Url; public uint Flags, Context; public nint Settings; }
    [DllImport("wintrust")] static extern int WinVerifyTrust(nint hwnd, ref Guid action, ref Data data);
    /// <summary>The company in the certificate, or nothing when the file isn't signed, was changed, or the certificate isn't trusted.</summary>
    public static string? Of(string path)
    {
        var f = new FileInfo { Size = Marshal.SizeOf<FileInfo>(), Path = path }; var p = Marshal.AllocHGlobal(f.Size); Marshal.StructureToPtr(f, p, false);
        try
        {
            var verify = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // Authenticode
            var d = new Data { Size = Marshal.SizeOf<Data>(), Ui = 2, Choice = 1, File = p, Action = 1 }; var r = WinVerifyTrust(-1, ref verify, ref d); d.Action = 2; _ = WinVerifyTrust(-1, ref verify, ref d);
            if (r != 0) return null;
#pragma warning disable SYSLIB0057 // the only call that reads the signer out of a signed file
            using var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return c.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
        finally { Marshal.DestroyStructure<FileInfo>(p); Marshal.FreeHGlobal(p); }
    }
    public static bool By(string path, string who) => Of(path) is { } s && s.StartsWith(who, StringComparison.OrdinalIgnoreCase);
}
