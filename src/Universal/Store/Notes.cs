using System.IO;
using Universal.Core;

namespace Universal.Store;

/// <summary>Something worth reading later. Do says what choosing it opens ("update" or "games"), Id is the game it's about.</summary>
internal sealed record Note(DateTime At, string Title, string? Body = null, string? Do = null, string? Id = null, bool Read = false);

/// <summary>The messages in the notifications panel, newest first. They're still there after a restart.</summary>
internal sealed class Notes(string file)
{
    const int Most = 40; readonly object gate = new(); readonly List<Note> all = [.. (Json.Load<List<Note>>(file) ?? []).Where(n => n is { Title.Length: > 0 }).Take(Most)];
    public event Action<Note[]>? Changed;
    public Note[] All { get { lock (gate) return [.. all]; } }
    /// <summary>The same title only stands there once. An update that was already read about doesn't ask for attention again.</summary>
    public void Add(Note n) => Edit(() => { var was = all.FirstOrDefault(x => x.Title == n.Title); if (was != null) all.Remove(was); all.Insert(0, was is { Read: true } && n.Do == "update" && was.Body == n.Body ? n with { Read = true } : n); if (all.Count > Most) all.RemoveRange(Most, all.Count - Most); return true; });
    public void Read() => Edit(() => { if (all.All(n => n.Read)) return false; for (var i = 0; i < all.Count; i++) all[i] = all[i] with { Read = true }; return true; });
    public void Drop(Predicate<Note> which) => Edit(() => all.RemoveAll(which) > 0);
    void Edit(Func<bool> f) { Note[] l; lock (gate) { if (!f()) return; l = [.. all]; try { Json.Save(file, all); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("messages: " + e.Message); } } Changed?.Invoke(l); }
}
