using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Summa.Shell;

/// <summary>The bits of Windows you'd otherwise reach for a mouse to change.</summary>
internal static class SystemControl
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator;
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IMMDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { [PreserveSig] int Activate(in Guid iid, int ctx, nint p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore s); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetAt(uint i, out PKEY k); [PreserveSig] int GetValue(in PKEY k, out PROPVARIANT v); }
    [StructLayout(LayoutKind.Sequential)] struct PKEY { public Guid Fmt; public uint Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort Vt, A, B, C; public nint P, Q; }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume { [PreserveSig] int F1(nint p); [PreserveSig] int F2(nint p); [PreserveSig] int GetChannelCount(out uint n); [PreserveSig] int SetDb(float v, nint g); [PreserveSig] int SetScalar(float v, nint g); [PreserveSig] int GetDb(out float v); [PreserveSig] int GetScalar(out float v); [PreserveSig] int F3(uint c, float v, nint g); [PreserveSig] int F4(uint c, float v, nint g); [PreserveSig] int F5(uint c, out float v); [PreserveSig] int F6(uint c, out float v); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, nint g); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }
    // Undocumented but unchanged since Windows 7; every audio switcher uses it because there is no public equivalent.
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClient;
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig { [PreserveSig] int P1(); [PreserveSig] int P2(); [PreserveSig] int P3(); [PreserveSig] int P4(); [PreserveSig] int P5(); [PreserveSig] int P6(); [PreserveSig] int P7(); [PreserveSig] int P8(); [PreserveSig] int P9(); [PreserveSig] int P10(); [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role); }

    static IAudioEndpointVolume? Endpoint()
    {
        try { ((IMMDeviceEnumerator)new MMDeviceEnumerator()).GetDefaultAudioEndpoint(0, 1, out var d); if (d is null) return null; d.Activate(typeof(IAudioEndpointVolume).GUID, 23, 0, out var o); return (IAudioEndpointVolume)o; } catch { return null; }
    }
    public static (int Level, bool Muted) Volume { get { var e = Endpoint(); if (e is null) return (-1, false); e.GetScalar(out var v); e.GetMute(out var m); return ((int)Math.Round(v * 100), m); } }
    public static void SetVolume(int pct) => Endpoint()?.SetScalar(Math.Clamp(pct, 0, 100) / 100f, 0);
    public static void SetMute(bool m) => Endpoint()?.SetMute(m, 0);
    public static List<object> AudioOutputs()
    {
        var list = new List<object>();
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator(); en.GetDefaultAudioEndpoint(0, 1, out var def); var defId = ""; def?.GetId(out defId);
            en.EnumAudioEndpoints(0, 1, out var c); c.GetCount(out var n);
            for (uint i = 0; i < n; i++)
            {
                c.Item(i, out var d); d.GetId(out var id); d.OpenPropertyStore(0, out var s);
                s.GetValue(new PKEY { Fmt = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 }, out var v);
                list.Add(new { id, name = Marshal.PtrToStringUni(v.P) ?? "Speakers", current = id == defId }); Marshal.FreeCoTaskMem(v.P);
            }
        }
        catch { }
        return list;
    }
    public static void SetAudioOutput(string id) { var p = (IPolicyConfig)new PolicyConfigClient(); for (var r = 0; r < 3; r++) p.SetDefaultEndpoint(id, r); }

    [DllImport("powrprof")] static extern bool SetSuspendState(bool hibernate, bool force, bool noWake);
    [DllImport("user32")] static extern bool LockWorkStation();
    [DllImport("powrprof")] static extern bool IsPwrHibernateAllowed();
    public static bool CanHibernate => IsPwrHibernateAllowed();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DISPLAYDEVICE { public int Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string? dev, uint i, ref DISPLAYDEVICE d, uint f);
    public static List<object> Screens()
    {
        var l = new List<object>();
        for (uint i = 0; ; i++)
        {
            var d = new DISPLAYDEVICE { Size = Marshal.SizeOf<DISPLAYDEVICE>() }; if (!EnumDisplayDevices(null, i, ref d, 0)) return l; if ((d.Flags & 1) == 0) continue;
            var m = new DISPLAYDEVICE { Size = Marshal.SizeOf<DISPLAYDEVICE>() }; l.Add(new { id = d.Name, name = EnumDisplayDevices(d.Name, 0, ref m, 0) && m.Text.Length > 0 ? m.Text : d.Text, main = (d.Flags & 4) != 0 });
        }
    }

    const string Links = @"Software\Classes\summa"; static readonly string[] OldLinks = [@"Software\Classes\universal", @"Software\Classes\marquee"];
    /// <summary>Lets shortcuts, Stream Deck buttons and web pages open summa:// links. A link can start or show a game, nothing else.</summary>
    public static bool LinksOn
    {
        get => OldLinks.Append(Links).Any(l => { using var k = Registry.CurrentUser.OpenSubKey(l + @"\shell\open\command"); return k?.GetValue("") is string s && Ours(s); });
        set { if (!value) { Registry.CurrentUser.DeleteSubKeyTree(Links, false); foreach (var l in OldLinks) Registry.CurrentUser.DeleteSubKeyTree(l, false); return; } using var k = Registry.CurrentUser.CreateSubKey(Links); k.SetValue("", "URL:Summa"); k.SetValue("URL Protocol", ""); using var c = k.CreateSubKey(@"shell\open\command"); c.SetValue("", $"\"{Core.Paths.Exe}\" {Core.Paths.DataArg}\"%1\""); }
    }
    public static void Shortcut(string id, string name)
    {
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; var safe = string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim();
        dynamic l = sh.CreateShortcut(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), safe + ".lnk")); l.TargetPath = Core.Paths.Exe; l.Arguments = Core.Paths.DataArg + "--start " + id; l.Description = "Play " + name + " with Summa"; l.Save();
    }
    public static void Power(string what)
    {
        switch (what)
        {
            case "sleep": Task.Run(async () => { await Task.Delay(400); SetSuspendState(false, false, false); }); break;
            case "hibernate": Task.Run(async () => { await Task.Delay(400); SetSuspendState(true, false, false); }); break;
            case "lock": LockWorkStation(); break;
            case "signout": Process.Start(new ProcessStartInfo("shutdown", "/l") { CreateNoWindow = true, UseShellExecute = false }); break;
            case "restart": Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
            case "shutdown": Process.Start(new ProcessStartInfo("shutdown", "/s /hybrid /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
            default: throw new ArgumentException(what);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct POWERSTATUS { public byte AC, Flag, Percent, Sys; public int Life, Full; }
    [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out POWERSTATUS s);
    public static object Status()
    {
        GetSystemPowerStatus(out var p); var v = Volume;
        var net = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && n.GetIPProperties().GatewayAddresses.Count > 0).Select(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "wifi" : "ethernet").FirstOrDefault() ?? "offline";
        return new { volume = v.Level, muted = v.Muted, battery = (p.Flag & 128) != 0 || p.Percent > 100 ? (int?)null : p.Percent, charging = p.AC == 1, network = net };
    }

    [DllImport("kernel32")] static extern uint SetThreadExecutionState(uint f);
    static long lastAwake;
    /// <summary>Controllers don't reset the idle timer, so do it for them.</summary>
    public static void StayAwake() { var t = Environment.TickCount64; if (t - lastAwake < 20_000) return; lastAwake = t; SetThreadExecutionState(0x3); }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>Whether Windows opens Game Bar on the Xbox button, which would fight with ours. On unless switched off.</summary>
    public static bool GameBarButton
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar"); return k?.GetValue("UseNexusForGameBarEnabled") is not 0; }
        set { using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\GameBar"); k.SetValue("UseNexusForGameBarEnabled", value ? 1 : 0, RegistryValueKind.DWord); }
    }
    public static bool Autostart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return Core.Paths.Former.Append("Summa").Any(n => k?.GetValue(n) is string s && Ours(s)); }
        set { using var k = Registry.CurrentUser.CreateSubKey(RunKey); foreach (var n in Core.Paths.Former) k.DeleteValue(n, false); if (value) k.SetValue("Summa", $"\"{Core.Paths.Exe}\""); else k.DeleteValue("Summa", false); }
    }
    /// <summary>Names a program in this folder, whether by its new name or one from before.</summary>
    static bool Ours(string command) => command.Contains(Core.Paths.App.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
