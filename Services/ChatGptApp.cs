using System.Buffers.Binary;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>The ChatGPT app for Windows keeps a copy of recent chats for its own search. Reads that copy only; sign-in data is stored elsewhere and is never opened.</summary>
public partial class Importer
{
    private static IEnumerable<string> GptFolders() => new[] { @"AppData\Local\Packages\OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0\LocalCache\Roaming\ChatGPT", @"AppData\Roaming\ChatGPT" }
        .Select(p => Path.Combine(AppPaths.Home, p, "IndexedDB", "https_chatgpt.com_0.indexeddb.leveldb")).Where(Directory.Exists);

    private int GptApp(SqliteConnection c, Dictionary<string, (long, long, long)> seen, HashSet<string> touched, ref int keys)
    {
        int added = 0;
        foreach (var dir in GptFolders())
            try
            {
                var files = new DirectoryInfo(dir).GetFiles().Where(f => f.Extension is ".ldb" or ".log").ToList(); long size = files.Sum(f => f.Length), time = files.Count == 0 ? 0 : files.Max(f => f.LastWriteTimeUtc.Ticks);
                if (seen.TryGetValue(dir, out var s) && s.Item1 == size && s.Item2 == time) continue;
                foreach (var o in LevelDb.Objects(files.Select(f => f.FullName)))
                {
                    if (o.GetValueOrDefault("id") is not string id || !o.TryGetValue("updateTime", out var u) || !o.TryGetValue("messages", out var ms)) continue;
                    double t = u is double d ? d : u is long n ? n : 0; if (t > 1e11) t /= 1000; if (t is < 1e9 or > 4e9) continue; var at = DateTimeOffset.FromUnixTimeMilliseconds((long)(t * 1000)).LocalDateTime;
                    var p = New("ChatGPT", id, o.GetValueOrDefault("title") as string ?? ""); var have = new HashSet<string>();
                    using (var q = Brain.Cmd(c, "SELECT k FROM msgs WHERE chat=$i", ("$i", AppPaths.Hash("ChatGPT/" + id, 10)))) using (var r = q.ExecuteReader()) while (r.Read()) have.Add(r.GetString(0));
                    // the copy does not say who wrote a message; after the empty first entry, question and answer take turns
                    var l = LevelDb.List(ms).OfType<Dictionary<string, object?>>().ToList(); if (l.Count > 0 && l[0].GetValueOrDefault("text") is not string { Length: > 0 }) l.RemoveAt(0);
                    for (int i = 0; i < l.Count; i++)
                        if (l[i].GetValueOrDefault("id") is string mid && l[i].GetValueOrDefault("text") is string text && !have.Contains($"gpt/{id}/{mid}") && !have.Contains($"gpa/{id}/{mid}")) Add(p, i % 2 == 0 ? "user" : "ai", at, text, $"gpa/{id}/{mid}");
                    if (p.Msgs.Count == 0) continue; if (p.Keys.Count > 0) keys += _b.Vault.AddFound(p.Keys);
                    using var w = c.BeginTransaction(); added += Save(c, w, p, touched); w.Commit();
                }
                Brain.Exec(c, "INSERT OR REPLACE INTO files VALUES($p,$s,$m,$s)", ("$p", dir), ("$s", size), ("$m", time));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Log.Write(e); } // the app is writing; the next look reads it
        return added;
    }
}

/// <summary>Just enough of Chromium's storage format to read saved objects: LevelDB files, Snappy blocks and V8 values. Anything unknown is skipped.</summary>
public static class LevelDb
{
    private class Bytes : IEqualityComparer<byte[]>
    {
        public bool Equals(byte[]? a, byte[]? b) => a.AsSpan().SequenceEqual(b); public int GetHashCode(byte[] b) { var h = new HashCode(); h.AddBytes(b); return h.ToHashCode(); }
    }

    public static IEnumerable<object?> List(object? o) => o as IEnumerable<object?> ?? (o as Dictionary<string, object?>)?.Values ?? Enumerable.Empty<object?>();

    public static IEnumerable<Dictionary<string, object?>> Objects(IEnumerable<string> files)
    {
        var live = new Dictionary<byte[], (ulong Seq, byte[] Value)>(new Bytes());
        void Put(byte[] key, ulong seq, byte[] value) { if (!live.TryGetValue(key, out var o) || seq >= o.Seq) live[key] = (seq, value); }
        foreach (var f in files)
        {
            byte[] d; using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { if (s.Length > 256 << 20) continue; d = new byte[s.Length]; d = d[..s.ReadAtLeast(d, d.Length, false)]; }
            try { if (f.EndsWith(".log")) ReadLog(d, Put); else ReadTable(d, Put); } catch (Exception e) when (Broken(e)) { }
        }
        foreach (var (_, v) in live.Values)
        {
            Dictionary<string, object?>? o = null;
            try { o = Value(v); } catch (Exception e) when (Broken(e)) { }
            if (o != null) yield return o;
        }
    }
    private static bool Broken(Exception e) => e is IndexOutOfRangeException or ArgumentException or InvalidDataException or OverflowException;

    private static int Var(ReadOnlySpan<byte> b, ref int i) { ulong v = 0; for (int s = 0; s < 64; s += 7) { var x = b[i++]; v |= (ulong)(x & 127) << s; if (x < 128) return checked((int)v); } throw new InvalidDataException(); }

    private static byte[] Snappy(ReadOnlySpan<byte> b)
    {
        int i = 0, n = Var(b, ref i), at = 0; if (n > 256 << 20) throw new InvalidDataException(); var o = new byte[n];
        while (i < b.Length)
        {
            int t = b[i++], len, back;
            if ((t & 3) == 0) { len = t >> 2; if (len >= 60) { int q = len - 59; len = 0; for (int k = 0; k < q; k++) len |= b[i++] << (8 * k); } len++; b.Slice(i, len).CopyTo(o.AsSpan(at)); i += len; at += len; continue; }
            if ((t & 3) == 1) { len = ((t >> 2) & 7) + 4; back = (t >> 5) << 8 | b[i++]; }
            else if ((t & 3) == 2) { len = (t >> 2) + 1; back = b[i] | b[i + 1] << 8; i += 2; }
            else { len = (t >> 2) + 1; back = BinaryPrimitives.ReadInt32LittleEndian(b[i..]); i += 4; }
            if (back <= 0 || back > at) throw new InvalidDataException(); for (; len > 0; len--, at++) o[at] = o[at - back];
        }
        return at == n ? o : throw new InvalidDataException();
    }

    private static byte[] Block(byte[] d, int at, int size) { var s = d.AsSpan(at, size); return d[at + size] == 1 ? Snappy(s) : s.ToArray(); }
    private static IEnumerable<(byte[] Key, byte[] Value)> Entries(byte[] b)
    {
        int end = b.Length - 4 - 4 * BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(b.Length - 4)), i = 0; var key = Array.Empty<byte>();
        while (i < end) { int same = Var(b, ref i), more = Var(b, ref i), len = Var(b, ref i); var k = new byte[same + more]; key.AsSpan(0, same).CopyTo(k); b.AsSpan(i, more).CopyTo(k.AsSpan(same)); key = k; i += more; yield return (k, b.AsSpan(i, len).ToArray()); i += len; }
    }
    private static void ReadTable(byte[] d, Action<byte[], ulong, byte[]> put)
    {
        int i = d.Length - 48; Var(d, ref i); Var(d, ref i); int at = Var(d, ref i), size = Var(d, ref i);
        foreach (var (_, h) in Entries(Block(d, at, size)))
        {
            int j = 0, a = Var(h, ref j), z = Var(h, ref j);
            try { foreach (var (k, v) in Entries(Block(d, a, z))) { var s = BinaryPrimitives.ReadUInt64LittleEndian(k.AsSpan(k.Length - 8)); put(k[..^8], s >> 8, (s & 255) == 1 ? v : Array.Empty<byte>()); } } catch (Exception e) when (Broken(e)) { }
        }
    }
    private static void ReadLog(byte[] d, Action<byte[], ulong, byte[]> put)
    {
        var rec = new MemoryStream(); int i = 0;
        while (i + 7 <= d.Length)
        {
            int left = 32768 - i % 32768; if (left < 7) { i += left; continue; }
            int len = d[i + 4] | d[i + 5] << 8, type = d[i + 6]; if (i + 7 + len > d.Length) break;
            if (type is 1 or 2) rec.SetLength(0); rec.Write(d, i + 7, len); i += 7 + len; if (type is not (1 or 4) || rec.Length < 12) continue;
            var b = rec.ToArray(); var seq = BinaryPrimitives.ReadUInt64LittleEndian(b); int n = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(8)), j = 12;
            try { for (int e = 0; e < n; e++) { var t = b[j++]; int kl = Var(b, ref j); var k = b.AsSpan(j, kl).ToArray(); j += kl; var v = Array.Empty<byte>(); if (t == 1) { int vl = Var(b, ref j); v = b.AsSpan(j, vl).ToArray(); j += vl; } put(k, seq + (ulong)e, v); } } catch (Exception e) when (Broken(e)) { }
        }
    }

    private static Dictionary<string, object?>? Value(byte[] v)
    {
        if (v.Length < 8) return null; int i = 0; Var(v, ref i); var b = v.AsSpan(i).ToArray();
        if (b.Length > 3 && b[0] == 0xff && b[1] == 0x11 && b[2] == 2) b = Snappy(b.AsSpan(3));
        for (int k = 0; k < Math.Min(80, b.Length - 1); k++) if (b[k] == 0xff && b[k + 1] is >= 13 and <= 16) return new V8(b, k + 2).Read(0) as Dictionary<string, object?>;
        return null;
    }
    private class V8
    {
        private readonly byte[] _b; private int _i; private readonly List<object?> _seen = new(); public V8(byte[] b, int i) { _b = b; _i = i; }
        private int N() => Var(_b, ref _i);
        private string Str(Encoding e) { int n = N(); var s = e.GetString(_b, _i, n); _i += n; return s; }
        public object? Read(int deep)
        {
            if (deep > 60) throw new InvalidDataException(); while (_b[_i] == 0) _i++;
            switch ((char)_b[_i++])
            {
                case '_': case '0': case '-': return null;
                case 'T': return true; case 'F': return false;
                case 'I': { ulong v = 0; for (int s = 0; ; s += 7) { var x = _b[_i++]; v |= (ulong)(x & 127) << s; if (x < 128) break; } return (long)(v >> 1) ^ -(long)(v & 1); }
                case 'U': return (long)N();
                case 'N': return Num(); case 'D': { var d = Num(); _seen.Add(d); return d; }
                case '"': return Str(Encoding.Latin1); case 'c': return Str(Encoding.Unicode); case 'S': return Str(Encoding.UTF8);
                case '^': return _seen[N()]; case '?': N(); return Read(deep);
                case 'o': { var o = Obj('{', deep); N(); return o; }
                case ';': { var o = Obj(':', deep); N(); return o; }
                case 'a': { N(); var o = Obj('@', deep); N(); N(); return o; }
                case 'A': { int n = N(); var l = new List<object?>(); _seen.Add(l); for (int k = 0; k < n; k++) l.Add(Read(deep + 1)); while (_b[_i] != '$') { Read(deep + 1); Read(deep + 1); } _i++; N(); N(); return l; }
                case '\'': { var l = new List<object?>(); _seen.Add(l); while (_b[_i] != ',') l.Add(Read(deep + 1)); _i++; N(); return l; }
                default: throw new InvalidDataException();
            }
        }
        private double Num() { var d = BinaryPrimitives.ReadDoubleLittleEndian(_b.AsSpan(_i)); _i += 8; return d; }
        private Dictionary<string, object?> Obj(char end, int deep) { var o = new Dictionary<string, object?>(); _seen.Add(o); while (_b[_i] != end) { var k = Convert.ToString(Read(deep + 1), System.Globalization.CultureInfo.InvariantCulture) ?? ""; o[k] = Read(deep + 1); } _i++; return o; }
    }
}
