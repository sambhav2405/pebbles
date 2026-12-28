using System.IO;
using System.Net.Http;
using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

namespace Pebbles.Services;

/// <summary>Search by meaning with a small open model (multilingual-e5-small, MIT) that runs on this PC. The model is downloaded once, after a click; chats never leave the PC.</summary>
public class Meaning : IDisposable
{
    // one fixed version, checked by fingerprint, so a changed file is never used
    private const string From = "https://huggingface.co/Xenova/multilingual-e5-small/resolve/761b726dd34fb83930e26aab4e9ac3899aa1fa78/";
    private static readonly (string Name, string Path, long Size, string Sha)[] Parts =
    {
        ("model.onnx", "onnx/model_int8.onnx", 118_100_000, "4d24e2bc01a447951524466ef533e52944bf48509e6552810bcee1a2711cb02c"),
        ("words.model", "sentencepiece.bpe.model", 5_100_000, "cfc8146abe2a0488e9e2a0c56de7952f7c11ab059eca145a0a727afce0db2865")
    };
    public const int Megabytes = 123;
    private static string Dir => Environment.GetEnvironmentVariable("PEBBLES_MODEL") is { Length: > 0 } d ? d : AppPaths.File("model");
    public static bool Ready => Parts.All(p => File.Exists(Path.Combine(Dir, p.Name)));

    public static async Task Download(Action<int> percent, CancellationToken stop = default)
    {
        Directory.CreateDirectory(Dir); using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; long done = 0, all = Parts.Sum(p => p.Size); var buf = new byte[1 << 17];
        foreach (var p in Parts)
        {
            var to = Path.Combine(Dir, p.Name); if (File.Exists(to)) { done += p.Size; continue; } var tmp = to + ".part"; string sha;
            using (var r = await http.GetAsync(From + p.Path, HttpCompletionOption.ResponseHeadersRead, stop))
            {
                r.EnsureSuccessStatusCode(); using var s = await r.Content.ReadAsStreamAsync(stop); using var f = File.Create(tmp); using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                while (true)
                {
                    using var slow = CancellationTokenSource.CreateLinkedTokenSource(stop); slow.CancelAfter(60_000); int n = await s.ReadAsync(buf, slow.Token); if (n == 0) break;
                    h.AppendData(buf, 0, n); await f.WriteAsync(buf.AsMemory(0, n), stop); done += n; percent((int)Math.Min(99, done * 100 / all));
                }
                sha = Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant();
            }
            if (sha != p.Sha) { File.Delete(tmp); throw new InvalidDataException("The download was damaged. Try again."); }
            File.Move(tmp, to, true);
        }
    }
    public static void Remove(Brain b) { if (Environment.GetEnvironmentVariable("PEBBLES_MODEL") == null) foreach (var p in Parts) File.Delete(Path.Combine(Dir, p.Name)); using var c = b.Open(); Brain.Exec(c, "DELETE FROM vecs; DELETE FROM bits; DELETE FROM learned"); }

    // ---- the model ----
    private readonly InferenceSession _run; private readonly SentencePieceTokenizer _cut; private readonly bool _types;
    public Meaning(int threads = 2)
    {
        using (var f = File.OpenRead(Path.Combine(Dir, "words.model"))) _cut = SentencePieceTokenizer.Create(f, false, false);
        using var o = new SessionOptions { IntraOpNumThreads = threads, InterOpNumThreads = 1 }; o.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        _run = new InferenceSession(Path.Combine(Dir, "model.onnx"), o); _types = _run.InputMetadata.ContainsKey("token_type_ids");
    }
    public void Dispose() => _run.Dispose();

    public long[] Ids(string text) => _cut.EncodeToIds(text).Take(254).Select(i => i == 0 ? 3L : i + 1L).Prepend(0L).Append(2L).ToArray();
    public float[] Vector(string text, bool question)
    {
        // the model numbers its words one higher than the word file does, and starts with 0 and ends with 2
        long[] ids; lock (_cut) ids = Ids((question ? "query: " : "passage: ") + text); int n = ids.Length; var shape = new[] { 1, n };
        var ones = new long[n]; Array.Fill(ones, 1L); var input = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids, shape)), NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(ones, shape)) };
        if (_types) input.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(new long[n], shape)));
        using var r = _run.Run(input); var h = r.First().AsEnumerable<float>().ToArray(); int d = h.Length / n; var v = new float[d];
        for (int i = 0; i < n; i++) for (int k = 0; k < d; k++) v[k] += h[i * d + k];
        float len = MathF.Sqrt(v.Sum(x => x * x)); for (int k = 0; k < d; k++) v[k] /= len; return v;
    }
    private static byte[] Small(float[] v) { var b = new byte[v.Length]; for (int i = 0; i < v.Length; i++) b[i] = (byte)(sbyte)Math.Clamp(MathF.Round(v[i] * 400), -127, 127); return b; }

    // ---- learning the chats ----
    /// <summary>Pieces of the chats with their meaning. Each piece says which chat and question it belongs to, because a piece alone is often not clear.</summary>
    public const string Table = "CREATE TABLE IF NOT EXISTS bits(id INTEGER PRIMARY KEY, m INTEGER, chat TEXT, at INTEGER, v BLOB); CREATE INDEX IF NOT EXISTS bits_chat ON bits(chat); CREATE INDEX IF NOT EXISTS bits_m ON bits(m); CREATE TABLE IF NOT EXISTS learned(chat TEXT PRIMARY KEY, upto INTEGER) WITHOUT ROWID;";
    private const string Waiting = "SELECT m.chat,MAX(m.id) AS top,COALESCE(MAX(l.upto),0) AS had FROM msgs m LEFT JOIN learned l ON l.chat=m.chat GROUP BY m.chat HAVING top>had";
    public static int Left(Brain b) { using var c = b.Open(); return Convert.ToInt32(Brain.One(c, $"SELECT COUNT(*) FROM ({Waiting})")); }
    /// <summary>What a chat says about itself has to be learned again, because a part of it was locked or changed.</summary>
    public const string Forget = "DELETE FROM bits WHERE chat=$c; DELETE FROM learned WHERE chat=$c";
    /// <summary>Cuts a text at spaces into pieces that share a little, so nothing is torn apart in the middle.</summary>
    public static IEnumerable<(int At, string Text)> Pieces(string t, int size = 800, int share = 120)
    {
        for (int i = 0; i < t.Length;)
        {
            int n = Math.Min(size, t.Length - i); if (i + n < t.Length && t.LastIndexOfAny(new[] { ' ', '\n' }, i + n - 1, n / 3) is > 0 and var s) n = s - i + 1; yield return (i, t.Substring(i, n)); if (i + n >= t.Length) yield break; i += Math.Max(1, n - share);
        }
    }
    /// <summary>Several pieces at once, each on a thread that gives way to every other program. False when it was told to stop.</summary>
    private bool Together(List<string> texts, int workers, Func<bool> more, out byte[][] v)
    {
        var o = v = new byte[texts.Count][]; int next = -1; bool go = true; Exception? broke = null;
        void Work() { try { for (int i; go && (i = Interlocked.Increment(ref next)) < texts.Count;) o[i] = Small(Vector(texts[i], false)); } catch (Exception e) { broke = e; go = false; } }
        var l = Enumerable.Range(0, Math.Min(workers, texts.Count)).Select(_ => new Thread(Work) { IsBackground = true, Priority = ThreadPriority.Lowest }).ToList(); foreach (var t in l) t.Start();
        foreach (var t in l) while (!t.Join(300)) if (!more()) go = false; if (broke != null) throw broke; return go;
    }
    /// <summary>How many may work at once: a quarter of the processor, and only one on battery.</summary>
    public static int Workers => ProjectScanner.IsOnBattery() ? 1 : Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
    /// <summary>Learns chats with something new, the newest first. Can stop and go on later. Returns how many chats are left.</summary>
    public int Learn(Brain b, Func<int, bool> more, int workers = 1)
    {
        using var c = b.Open(); var wait = new List<(string Chat, long Top, long Upto)>(); using (var q = Brain.Cmd(c, Waiting + " ORDER BY top DESC")) using (var r = q.ExecuteReader()) while (r.Read()) wait.Add((r.GetString(0), r.GetInt64(1), r.GetInt64(2)));
        for (int k = 0, size = 200; k < wait.Count; k++)
        {
            if (!more(wait.Count - k)) return wait.Count - k; var (chat, top, upto) = wait[k]; var l = new List<(long Id, bool Ai, string Text)>();
            // the question before the first new message belongs to its answer
            using (var q = Brain.Cmd(c, "SELECT id,role='ai',text FROM msgs WHERE chat=$c AND id>=COALESCE((SELECT MAX(id) FROM msgs WHERE chat=$c AND id<=$u AND role<>'ai'),0) AND id<=$t ORDER BY id LIMIT $n", ("$c", chat), ("$u", upto), ("$t", top), ("$n", size))) using (var r = q.ExecuteReader()) while (r.Read()) l.Add((r.GetInt64(0), r.GetInt64(1) == 1, r.GetString(2)));
            // a very long chat goes in parts, so Pebbles can be closed in between
            if (l.Count == size && l[^1].Id < top) { int cut = l.FindLastIndex(x => !x.Ai); k--; if (cut <= 0) { size *= 8; continue; } top = l[cut].Id; l.RemoveRange(cut, l.Count - cut); wait[k + 1] = (chat, wait[k + 1].Top, top); }
            size = 200; var head = ""; using (var q = Brain.Cmd(c, "SELECT title,project FROM chats WHERE id=$c", ("$c", chat))) using (var r = q.ExecuteReader()) if (r.Read()) head = $"{(Topics.Is(r.GetString(1)) ? "" : r.GetString(1) + ". ")}{(r.GetString(0) == Sections.LockedTitle ? "" : Brain.First(r.GetString(0), 80))}";
            var made = new List<(long Id, int At, string Text)>(); long first = l.Count > 0 ? l[0].Id : 0;
            for (int i = 0; i < l.Count;)
            {
                // what was asked and how it ended; the AI's steps in between say little and would take long
                var ask = l[i].Ai ? (Id:0L,Ai:false,Text:string.Empty) : l[i]; if (!l[i].Ai) i++; (long Id, bool Ai, string Text) end = (0L,false,string.Empty); while (i < l.Count && l[i].Ai) end = l[i++];
                if (ask.Id != 0 && ask.Text == Sections.Locked) continue; if (end.Text == Sections.Locked) end = (0L,false,string.Empty); var about = ask.Id == 0 ? "" : Brain.First(ask.Text, 160);
                if (ask.Id > 0 && ask.Text.Length < 260 && end.Id != 0) { made.Add((ask.Id, 0, $"{head}\n{ask.Text}\n{(end.Text.Length > 500 ? end.Text[..500] : end.Text)}")); if (end.Text.Length < 500) continue; }
                else if (ask.Id > 0) foreach (var (at, x) in Pieces(ask.Text.Length > 2400 ? ask.Text[..2400] : ask.Text)) made.Add((ask.Id, at, $"{head}\n{x}"));
                if (end.Id != 0) foreach (var (at, x) in Pieces(end.Text.Length > 3200 ? end.Text[..3200] : end.Text)) made.Add((end.Id, at, $"{head}\n{about}\n{x}"));
            }
            if (!Together(made.Select(x => x.Text).ToList(), workers, () => more(wait.Count - k), out var v)) return wait.Count - k;
            using var t = c.BeginTransaction(); void X(string sql, params (string, object?)[] a) { using var u = Brain.Cmd(c, sql, a); u.Transaction = t; u.ExecuteNonQuery(); }
            X("DELETE FROM bits WHERE chat=$c AND m>=$f", ("$c", chat), ("$f", first)); X("DELETE FROM vecs WHERE chat=$c", ("$c", chat));
            for (int i = 0; i < made.Count; i++) X("INSERT INTO bits(m,chat,at,v) VALUES($m,$c,$a,$v)", ("$m", made[i].Id), ("$c", chat), ("$a", made[i].At), ("$v", v[i])); X("INSERT OR REPLACE INTO learned VALUES($c,$t)", ("$c", chat), ("$t", top)); t.Commit();
        }
        return 0;
    }

    public record Near(string Chat, long Msg, int At, float How);
    /// <summary>The pieces nearest in meaning, best first. How is 0 for an average piece and 1 for the same text.</summary>
    public List<Near> Nearest(Brain b, string question, int limit, int perChat = 1)
    {
        using var c = b.Open(); var fresh = Fill(c); if (_all.Count == 0) return new();
        // the same question is looked up several times for one answer
        if (fresh || _last.Q != question) { var q = Vector(question, true); if (q.Length != _mean.Length) return new(); TensorPrimitives.Subtract(q, _mean, q); var h = new float[_all.Count]; Parallel.For(0, h.Length, i => h[i] = TensorPrimitives.CosineSimilarity(q, _all[i].V)); _last = (question, h); }
        var how = _last.How; var o = new List<Near>(); var had = new Dictionary<string, int>(); var best = new PriorityQueue<int, float>(how.Length); best.EnqueueRange(how.Select((x, i) => (i, -x)));
        while (o.Count < limit && best.TryDequeue(out var i, out _)) { var x = _all[i]; int n = had.GetValueOrDefault(x.Chat); if (n >= perChat) continue; had[x.Chat] = n + 1; o.Add(new(x.Chat, x.Msg, x.At, how[i])); }
        return o;
    }
    private readonly List<(string Chat, long Msg, int At, float[] V)> _all = new(); private float[] _mean = Array.Empty<float>(); private (string Q, float[] How) _last = ("", Array.Empty<float>()); private (long N, long Top, long Old) _had = (-1, 0, 0);
    /// <summary>Reads what was learned once and keeps it while people are searching. Later only new pieces are added.</summary>
    private bool Fill(Microsoft.Data.Sqlite.SqliteConnection c)
    {
        long L(string sql) => Convert.ToInt64(Brain.One(c, sql) ?? 0L); long n = L("SELECT COUNT(*) FROM bits"), top = L("SELECT COALESCE(MAX(id),0) FROM bits"), old = L("SELECT COUNT(*) FROM vecs"); if (_had == (n, top, old)) return false;
        bool more = _mean.Length > 0 && old == _had.Old && top > _had.Top && L($"SELECT COUNT(*) FROM bits WHERE id<={_had.Top}") == _had.N; int from = more ? _all.Count : 0; if (!more) { _all.Clear(); _mean = Array.Empty<float>(); }
        // chats not learned in pieces yet are found by what an older version knew of them
        using (var s = Brain.Cmd(c, $"SELECT m,chat,v,at FROM bits WHERE id>{(more ? _had.Top : 0)}" + (more ? "" : " UNION ALL SELECT m,chat,v,0 FROM vecs"))) using (var r = s.ExecuteReader()) while (r.Read())
        {
            var v = MemoryMarshal.Cast<byte, sbyte>((byte[])r[2]); if (_all.Count > 0 && _all[0].V.Length != v.Length) continue; var f = new float[v.Length]; for (int i = 0; i < f.Length; i++) f[i] = v[i] / 400f; _all.Add((r.GetString(1), r.GetInt64(0), r.GetInt32(3), f));
        }
        _had = (n, top, old); if (_all.Count == 0) return true;
        // this model finds everything a little alike; taking away what all chats share leaves what makes each one different
        if (_mean.Length == 0) { _mean = new float[_all[0].V.Length]; foreach (var x in _all) TensorPrimitives.Add(_mean, x.V, _mean); TensorPrimitives.Divide(_mean, _all.Count, _mean); }
        for (int i = from; i < _all.Count; i++) TensorPrimitives.Subtract(_all[i].V, _mean, _all[i].V); return true;
    }
}

/// <summary>Keeps the model in memory only while someone is searching.</summary>
public static class MeaningHost
{
    private static readonly object L = new(); private static Meaning? _m; private static DateTime _used; private static bool _bad;
    private static readonly Timer Idle = new(_ =>
    {
        lock (L)
            if (_m != null && DateTime.Now - _used > TimeSpan.FromSeconds(60))
            {
                _m.Dispose();
                _m = null;
                GC.Collect(2, GCCollectionMode.Optimized, false);
            }
    }, null, 30_000, 30_000);
    /// <summary>Loads the model and the chats before the first question comes.</summary>
    public static void Warm(Brain b) { try { Near(b, "hello", 1); } catch (Exception e) { Log.Write(e); } }
    public static void Close() { lock (L) { _m?.Dispose(); _m = null; } }
    public static List<Meaning.Near>? Near(Brain b, string text, int limit, int perChat = 1)
    {
        if (_bad || !Meaning.Ready) return null;
        lock (L)
            try { _m ??= new Meaning(); _used = DateTime.Now; GC.KeepAlive(Idle); return _m.Nearest(b, text, limit, perChat); }
            catch (Exception e) { Log.Write(e); _bad = true; return null; } // exact search still works
    }

    public static float[]? VectorCached(string text, bool question)
    {
        if (_bad || !Meaning.Ready) return null;
        lock (L)
            try { _m ??= new Meaning(); _used = DateTime.Now; GC.KeepAlive(Idle); return _m.Vector(text, question); }
            catch (Exception e) { Log.Write(e); _bad = true; return null; }
    }
}
