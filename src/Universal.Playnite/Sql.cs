using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Playnite.SDK.Data;

namespace Universal.Playnite
{
    /// <summary>Reads a database with the SQLite that's part of Windows.</summary>
    sealed class WinSql : ISQLite
    {
        const string D = "winsqlite3.dll"; const CallingConvention C = CallingConvention.StdCall; IntPtr db;
        [DllImport(D, CallingConvention = C)] static extern int sqlite3_open_v2(byte[] f, out IntPtr db, int flags, IntPtr vfs); [DllImport(D, CallingConvention = C)] static extern int sqlite3_close_v2(IntPtr db); [DllImport(D, CallingConvention = C)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] q, int n, out IntPtr st, IntPtr tail); [DllImport(D, CallingConvention = C)] static extern int sqlite3_step(IntPtr st); [DllImport(D, CallingConvention = C)] static extern int sqlite3_finalize(IntPtr st);
        [DllImport(D, CallingConvention = C)] static extern int sqlite3_column_count(IntPtr st); [DllImport(D, CallingConvention = C)] static extern IntPtr sqlite3_column_name(IntPtr st, int i); [DllImport(D, CallingConvention = C)] static extern int sqlite3_column_type(IntPtr st, int i); [DllImport(D, CallingConvention = C)] static extern long sqlite3_column_int64(IntPtr st, int i); [DllImport(D, CallingConvention = C)] static extern double sqlite3_column_double(IntPtr st, int i); [DllImport(D, CallingConvention = C)] static extern IntPtr sqlite3_column_blob(IntPtr st, int i); [DllImport(D, CallingConvention = C)] static extern int sqlite3_column_bytes(IntPtr st, int i); [DllImport(D, CallingConvention = C)] static extern int sqlite3_bind_text(IntPtr st, int i, byte[] s, int n, IntPtr free); [DllImport(D, CallingConvention = C)] static extern IntPtr sqlite3_errmsg(IntPtr db);
        static byte[] Z(string s) => Encoding.UTF8.GetBytes(s + "\0"); static string S(IntPtr p, int n = -1) { if (p == IntPtr.Zero) return null; if (n < 0) for (n = 0; Marshal.ReadByte(p, n) != 0;) n++; var b = new byte[n]; Marshal.Copy(p, b, 0, n); return Encoding.UTF8.GetString(b); }
        public WinSql(string f) { if (sqlite3_open_v2(Z(f), out db, 1, IntPtr.Zero) != 0) throw new InvalidOperationException("The database can't be opened: " + f); }
        public List<T> Query<T>(string q, params object[] args) where T : new()
        {
            if (sqlite3_prepare_v2(db, Z(q), -1, out var st, IntPtr.Zero) != 0) throw new InvalidOperationException(S(sqlite3_errmsg(db))); var r = new List<T>();
            try
            {
                for (var i = 0; i < (args?.Length ?? 0); i++) { var b = Encoding.UTF8.GetBytes(Convert.ToString(args[i], System.Globalization.CultureInfo.InvariantCulture)); sqlite3_bind_text(st, i + 1, b, b.Length, new IntPtr(-1)); }
                var n = sqlite3_column_count(st); var ps = Enumerable.Range(0, n).Select(i => typeof(T).GetProperty(S(sqlite3_column_name(st, i)), BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance)).ToArray();
                while (sqlite3_step(st) == 100)
                {
                    var o = new T(); r.Add(o);
                    for (var i = 0; i < n; i++)
                    {
                        if (ps[i]?.CanWrite != true) continue; object v = null; var len = sqlite3_column_bytes(st, i); switch (sqlite3_column_type(st, i)) { case 1: v = sqlite3_column_int64(st, i); break; case 2: v = sqlite3_column_double(st, i); break; case 3: v = S(sqlite3_column_blob(st, i), len); break; case 4: { var b = new byte[len]; Marshal.Copy(sqlite3_column_blob(st, i), b, 0, len); v = b; break; } }
                        if (v != null) try { var t = Nullable.GetUnderlyingType(ps[i].PropertyType) ?? ps[i].PropertyType; ps[i].SetValue(o, t.IsInstanceOfType(v) ? v : t.IsEnum ? Enum.ToObject(t, v) : Convert.ChangeType(v, t, System.Globalization.CultureInfo.InvariantCulture)); } catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException) { }
                    }
                }
            }
            finally { sqlite3_finalize(st); } return r;
        }
        public void Dispose() { if (db != IntPtr.Zero) sqlite3_close_v2(db); db = IntPtr.Zero; }
    }
}
