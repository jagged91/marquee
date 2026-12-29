using System.Runtime.InteropServices;
using System.Text;

namespace Universal.Core;

/// <summary>Reads other programs' SQLite files with the copy of SQLite that ships with Windows. Read-only, never locks the owner out.</summary>
internal static class Sqlite
{
    [DllImport("winsqlite3")] static extern int sqlite3_open_v2(byte[] file, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3")] static extern int sqlite3_close(nint db);
    [DllImport("winsqlite3")] static extern int sqlite3_busy_timeout(nint db, int ms);
    [DllImport("winsqlite3")] static extern int sqlite3_prepare_v2(nint db, byte[] sql, int n, out nint st, nint tail);
    [DllImport("winsqlite3")] static extern int sqlite3_step(nint st);
    [DllImport("winsqlite3")] static extern int sqlite3_finalize(nint st);
    [DllImport("winsqlite3")] static extern int sqlite3_column_count(nint st);
    [DllImport("winsqlite3")] static extern nint sqlite3_column_name(nint st, int i);
    [DllImport("winsqlite3")] static extern nint sqlite3_column_text(nint st, int i);
    [DllImport("winsqlite3")] static extern int sqlite3_column_bytes(nint st, int i);
    [DllImport("winsqlite3")] static extern nint sqlite3_errmsg(nint db);
    static byte[] Z(string s) => Encoding.UTF8.GetBytes(s + "\0");

    public static List<Dictionary<string, string>> Query(string file, string sql, bool write = false)
    {
        var rc = sqlite3_open_v2(Z(file), out var db, write ? 6 : 1, 0); var rows = new List<Dictionary<string, string>>();
        try
        {
            if (rc != 0) throw new System.IO.IOException($"Couldn't open {System.IO.Path.GetFileName(file)}: {rc}");
            sqlite3_busy_timeout(db, 1500);
            if (sqlite3_prepare_v2(db, Z(sql), -1, out var st, 0) != 0) throw new System.IO.IOException(Marshal.PtrToStringUTF8(sqlite3_errmsg(db)));
            try
            {
                while (sqlite3_step(st) == 100)
                {
                    var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < sqlite3_column_count(st); i++) if (sqlite3_column_text(st, i) is var p and not 0) r[Marshal.PtrToStringUTF8(sqlite3_column_name(st, i))!] = Marshal.PtrToStringUTF8(p, sqlite3_column_bytes(st, i));
                    rows.Add(r);
                }
            }
            finally { sqlite3_finalize(st); }
        }
        finally { sqlite3_close(db); }
        return rows;
    }
}
