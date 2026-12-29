using System.IO;
using System.Runtime.InteropServices;
using Universal.Core;

namespace Universal.Files;

internal static class FileService
{
    public static object Places()
    {
        var u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var places = new[] { ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)), ("Downloads", Path.Combine(u, "Downloads")), ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)), ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)), ("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)) };
        return new
        {
            drives = DriveInfo.GetDrives().Where(d => { try { return d.IsReady; } catch { return false; } }).Select(d => new { path = d.Name, label = string.IsNullOrEmpty(d.VolumeLabel) ? "Local disk" : d.VolumeLabel, total = d.TotalSize, free = d.AvailableFreeSpace, type = d.DriveType.ToString().ToLowerInvariant() }).ToList(),
            places = places.Where(p => Directory.Exists(p.Item2)).Select(p => new { label = p.Item1, path = p.Item2 }).ToList(),
        };
    }

    public static object List(string path)
    {
        var dir = new DirectoryInfo(path); if (!dir.Exists) throw new IOException("That folder is no longer there.");
        var items = dir.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
            .Select(i => new { name = i.Name, path = i.FullName, dir = i is DirectoryInfo, size = i is FileInfo f ? f.Length : 0, modified = i.LastWriteTime })
            .OrderByDescending(i => i.dir).ThenBy(i => i.name, StringComparer.CurrentCultureIgnoreCase).Take(5000).ToList();
        return new { path = dir.FullName, parent = dir.Parent?.FullName, items };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT { public nint Hwnd; public uint Func; public string From; public string? To; public ushort Flags; [MarshalAs(UnmanagedType.Bool)] public bool Aborted; public nint Map; public string? Title; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
    const ushort Undo = 0x40, NoConfirm = 0x10, NoConfirmDir = 0x200, WarnNuke = 0x4000, RenameClash = 0x8;

    static void Op(uint func, IEnumerable<string> from, string? to, ushort flags)
    {
        var o = new SHFILEOPSTRUCT { Hwnd = 0, Func = func, From = string.Join('\0', from) + "\0\0", To = to is null ? null : to + "\0\0", Flags = flags };
        var r = SHFileOperation(ref o);
        if (o.Aborted) throw new IOException("Cancelled.");
        if (r != 0) throw new IOException($"Windows couldn't finish that (code {r}).");
    }
    public static void Copy(string[] from, string to) => Op(2, from, to, Undo | RenameClash);
    public static void Move(string[] from, string to) => Op(1, from, to, Undo | RenameClash);
    /// <summary>Always the Recycle Bin. If something is too big for it, Windows asks before deleting for good.</summary>
    public static void Recycle(string[] from) => Op(3, from, null, Undo | NoConfirm | WarnNuke);
    public static string Rename(string path, string name)
    {
        CheckName(name); var to = Path.Combine(Path.GetDirectoryName(path)!, name);
        if (Path.Exists(to) && !to.Equals(path, StringComparison.OrdinalIgnoreCase)) throw new IOException("Something with that name is already here.");
        if (Directory.Exists(path)) Directory.Move(path, to); else File.Move(path, to);
        return to;
    }
    public static string NewFolder(string parent, string name) { CheckName(name); var p = Path.Combine(parent, name); if (Path.Exists(p)) throw new IOException("Something with that name is already here."); return Directory.CreateDirectory(p).FullName; }
    static void CheckName(string n) { if (string.IsNullOrWhiteSpace(n) || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || n is "." or "..") throw new IOException("That name can't be used for a file or folder."); }
}
