using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Universal.Core;
using Universal.Native;

namespace Universal.Store;

/// <summary>
/// Puts new files in the place of old ones as a single step. Every old file is moved aside first and written down in a journal, so a
/// swap that fails, or that a crash or power cut interrupts, is undone completely. What was moved aside goes once the swap is finished.
/// </summary>
internal sealed class Swap : IDisposable
{
    static string Root => Path.Combine(Paths.Data, "swap");
    readonly string dir, at; readonly StreamWriter journal; bool done;
    public Swap(string dir)
    {
        this.dir = Path.GetFullPath(dir).TrimEnd('\\'); at = Path.Combine(Root, Guid.NewGuid().ToString("n")[..10]); Directory.CreateDirectory(at);
        journal = new(new FileStream(Path.Combine(at, "journal"), FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true }; journal.WriteLine(this.dir);
    }
    string In(string rel) { var p = Path.GetFullPath(Path.Combine(dir, rel)); return p.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) ? p : throw new IOException("The update tries to write outside its folder, so it was rejected."); }
    /// <param name="mine">Whether a folder that has to make way for a file holds something of the player's. Then it stays, under another name.</param>
    public void Put(string from, string rel, Func<string, bool>? mine = null)
    {
        var to = In(rel);
        // Releases do turn a folder into a file, or a file into a folder.
        for (var up = Path.GetDirectoryName(rel); !string.IsNullOrEmpty(up); up = Path.GetDirectoryName(up)) if (File.Exists(In(up))) Aside(In(up), up);
        if (Directory.Exists(to)) { if (mine?.Invoke(to) == true) Rename(to, rel); else Aside(to, rel, true); }
        if (File.Exists(to)) Aside(to, rel); else journal.WriteLine("+" + rel);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Move(from, to);
    }
    public void Drop(string rel) { var p = In(rel); if (File.Exists(p)) Aside(p, rel); }
    void Aside(string file, string rel, bool folder = false)
    {
        // Files from inside this folder may be there already.
        var k = Path.Combine(at, folder ? "folders" : "old", rel); Directory.CreateDirectory(Path.GetDirectoryName(k)!); journal.WriteLine((folder ? "/" : "=") + rel); if (folder) Directory.Move(file, k); else File.Move(file, k);
    }
    const string Spare = ".old";
    void Rename(string folder, string rel) { var n = 1; string To() => rel + Spare + (n > 1 ? n.ToString() : ""); while (Directory.Exists(In(To())) || File.Exists(In(To()))) n++; journal.WriteLine($">{n}|{rel}"); Directory.Move(folder, In(To())); }

    /// <summary>From here on the new files count. Without the journal nothing can be put back.</summary>
    public void Finish() { journal.Dispose(); File.Delete(Path.Combine(at, "journal")); done = true; Clear(at); }
    public void Dispose() { if (done) return; journal.Dispose(); done = true; Undo(at); }

    static void Undo(string at)
    {
        var f = Path.Combine(at, "journal"); var l = File.ReadAllLines(f); if (l.Length == 0) { Clear(at); return; } var whole = true;
        foreach (var line in l.Skip(1).Reverse())
            try
            {
                if (line.Length < 2) continue;
                if (line[0] == '>' && line[1..].Split('|', 2) is [var n, var rel]) { var home = Path.Combine(l[0], rel); var spare = home + Spare + (n == "1" ? "" : n); if (Directory.Exists(spare) && !Directory.Exists(home)) Directory.Move(spare, home); continue; }
                if (line[0] == '/') { var home = Path.Combine(l[0], line[1..]); var folder = Path.Combine(at, "folders", line[1..]); if (Directory.Exists(folder)) Directory.Move(folder, home); continue; }
                var to = Path.Combine(l[0], line[1..]); var kept = Path.Combine(at, "old", line[1..]);
                if (line[0] == '+') { if (File.Exists(to)) File.Delete(to); } else if (File.Exists(kept)) { if (Directory.Exists(to) && !Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).Any()) Directory.Delete(to, true); Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Move(kept, to, true); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { whole = false; Log.Error("putting back " + line, e); }
        // Anything that wouldn't go back stays here with its journal, and the next start tries again.
        if (whole) Clear(at);
        Log.Info($"swap undone in {l[0]}, {(whole ? "all of it" : "not all of it")}");
    }
    static void Clear(string d) { try { foreach (var f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("cleaning up: " + e.Message); } }

    /// <summary>On start, before anything uses the folders: undoes what was interrupted, and clears downloads that never got anywhere.</summary>
    public static void Recover()
    {
        try
        {
            if (Directory.Exists(Root)) foreach (var d in Directory.GetDirectories(Root)) if (File.Exists(Path.Combine(d, "journal"))) Undo(d); else Clear(d);
            var left = Path.Combine(Paths.Cache, "install"); if (Directory.Exists(left)) foreach (var d in Directory.GetDirectories(left)) Clear(d);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("recovering", e); }
    }
}

/// <summary>What a download has to be before it may take an older version's place, and which files in that place are the player's.</summary>
internal static class Fit
{
    /// <summary>Why Windows couldn't run this program, or null when it looks right. Reads the headers, and that every part they list is really there.</summary>
    internal static string? Broken(string file, bool program = true)
    {
        using var s = File.OpenRead(file); using var r = new BinaryReader(s);
        try
        {
            if (s.Length < 64 || r.ReadUInt16() != 0x5A4D) return program ? "isn't a Windows program" : null;
            s.Position = 60; var pe = r.ReadUInt32(); if (pe + 24 > s.Length) return program ? "isn't a Windows program" : null;
            s.Position = pe; if (r.ReadUInt32() != 0x4550) return program ? "isn't a Windows program" : null;
            var machine = r.ReadUInt16(); if (program && machine is not (0x8664 or 0x14C)) return "is made for a different kind of PC";
            var parts = r.ReadUInt16(); s.Position = pe + 20; var optional = r.ReadUInt16(); s.Position = pe + 24 + optional;
            for (var i = 0; i < parts; i++) { var head = r.ReadBytes(40); if (head.Length < 40) return "is cut short"; long size = BitConverter.ToUInt32(head, 16), start = BitConverter.ToUInt32(head, 20); if (start > 0 && size > 0 && start + size > s.Length) return "is cut short"; }
            return null;
        }
        catch (EndOfStreamException) { return "is cut short"; }
    }

    /// <summary>The program in the new files that takes over from the old one: the same path, or a new name in the same place.</summary>
    internal static string? Program(string from, string? was, string? rx)
    {
        if (was != null && File.Exists(Path.Combine(from, was))) return was;
        var all = Directory.EnumerateFiles(from, "*.exe", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(from, f)).ToList();
        if (rx != null && all.Where(f => Regex.IsMatch(Path.GetFileName(f), rx, RegexOptions.IgnoreCase)).OrderBy(f => f.Length).FirstOrDefault() is { } hit) return hit;
        return was is null ? null : all.FirstOrDefault(f => Shape(f) == Shape(was));
    }
    /// <summary>A name without its version, date or build, so two releases' files can be told to be the same thing.</summary>
    internal static string Shape(string name) => Regex.Replace(Regex.Replace(name.ToLowerInvariant(), @"(?<![a-z0-9])(?=[a-f]*\d)[0-9a-f]{7,40}(?![a-z0-9])", "#"), @"(?<![a-z0-9])[vr]?\d+([._-]\d+)*(?![a-z0-9])", "#");

    /// <summary>Stops an update that couldn't replace what's installed. Returns the program it brings.</summary>
    public static string Check(string from, string dir, string? was, string? rx, string name)
    {
        var program = Program(from, was, rx) ?? throw new IOException($"The new version of {name} doesn't have its program where Universal expects it, so the one you have was kept.");
        if (was != null && !string.Equals(Path.GetDirectoryName(program), Path.GetDirectoryName(was), StringComparison.OrdinalIgnoreCase)) throw new IOException($"The new version of {name} is laid out differently, so it can't take the old one's place. The one you have was kept.");
        Sound(from, program, name); Idle(dir, name); return program;
    }
    public static void Sound(string from, string? program, string name)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".exe" or ".dll"))
            if (Broken(f, Path.GetRelativePath(from, f).Equals(program, StringComparison.OrdinalIgnoreCase)) is { } why) throw new IOException($"The new version of {name} is damaged: {Path.GetFileName(f)} {why}. The one you have was kept.");
    }
    public static void Idle(string dir, string name)
    {
        foreach (var p in Process.GetProcesses()) using (p) if (p.Id > 4 && Win32.ProcessPath((uint)p.Id) is { } f && Util.Under(f, dir)) throw new IOException($"{name} is running. Close it, then update.");
    }

    // ---------- whose file is it ----------
    static string List(string key) => Path.Combine(Paths.Data, "shipped", Regex.Replace(key, @"[^\w.-]", ".") + ".txt");
    static bool Code(string f) => Path.GetExtension(f).ToLowerInvariant() is ".exe" or ".dll" or ".pdb" or ".sys" or ".com" or ".ocx";
    internal static Dictionary<string, (long Size, long Time)>? Shipped(string key)
    {
        if (!File.Exists(List(key))) return null; var d = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in File.ReadLines(List(key))) if (l.Split('|', 3) is [var a, var b, var f] && long.TryParse(a, out var size) && long.TryParse(b, out var time)) d[f] = (size, time);
        return d;
    }
    public static void Forget(string key) { try { File.Delete(List(key)); } catch (IOException) { } }

    /// <summary>A setting or a save that was changed since it was put there. Programs are never the player's.</summary>
    internal static bool Changed(string file, string rel, Dictionary<string, (long Size, long Time)>? shipped)
    {
        var i = new FileInfo(file); if (!i.Exists || Code(rel)) return false;
        if (shipped != null) return !shipped.TryGetValue(rel, out var s) || s.Size != i.Length || s.Time != i.LastWriteTimeUtc.Ticks;
        return i.LastWriteTimeUtc > i.CreationTimeUtc.AddMinutes(2); // installed before there was a list
    }

    /// <summary>
    /// Moves a checked new version in. What the last version brought and this one doesn't is taken away, and everything that was added or
    /// changed stays. "mine" settles it for files that need another rule. If "also" fails, the old version goes back.
    /// </summary>
    public static void Replace(string from, string dir, string key, Func<string, bool?>? mine = null, Action? also = null, IEnumerable<string>? gone = null)
    {
        var shipped = Shipped(key); var fresh = Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(from, f)).ToList(); var names = fresh.ToHashSet(StringComparer.OrdinalIgnoreCase); var kept = 0; var list = new StringBuilder();
        using (var swap = new Swap(dir))
        {
            foreach (var f in shipped?.Keys.Where(f => !Changed(Path.Combine(dir, f), f, shipped)) ?? gone?.Where(Code) ?? []) if (!names.Contains(f) && mine?.Invoke(f) != true) swap.Drop(f);
            foreach (var f in fresh)
            {
                var to = Path.Combine(dir, f); if (File.Exists(to) && (mine?.Invoke(f) ?? Changed(to, f, shipped))) { kept++; if (shipped?.TryGetValue(f, out var s) == true) list.Append($"{s.Size}|{s.Time}|{f}\n"); continue; }
                swap.Put(Path.Combine(from, f), f, d => shipped is null || Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any(x => !shipped.ContainsKey(Path.GetRelativePath(dir, x)) || Changed(x, Path.GetRelativePath(dir, x), shipped))); var i = new FileInfo(to); list.Append($"{i.Length}|{i.LastWriteTimeUtc.Ticks}|{f}\n");
            }
            also?.Invoke(); swap.Finish();
        }
        Directory.CreateDirectory(Path.GetDirectoryName(List(key))!); File.WriteAllText(List(key), list.ToString()); if (kept > 0) Log.Info($"{key}: {kept} changed files kept");
    }
}
