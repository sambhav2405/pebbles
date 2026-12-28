using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>One locked piece on the live way. A chat is a head and parts of 40 messages, so a new message sends a few lines and not the whole chat.</summary>
public class LivePiece
{
    /// <summary>"who", "part", "did", "head" or "gone".</summary>
    public string Kind { get; set; } = "";
    public string By { get; set; } = ""; public string Login { get; set; } = ""; public string Key { get; set; } = "";
    public string Id { get; set; } = ""; public string Source { get; set; } = ""; public string Title { get; set; } = ""; public string Started { get; set; } = ""; public string Updated { get; set; } = "";
    public int N { get; set; } public int Part { get; set; } public string Slot { get; set; } = "";
    public List<SharedMsg> Messages { get; set; } = new(); public List<Step> Steps { get; set; } = new();
}

/// <summary>
/// The fast way between the PCs of one team: a small server in the free Cloudflare account of one of them. Everything is locked with the team code before it leaves, like on GitHub.
/// GitHub stays the complete copy; this only carries what is new. When it is not there, nothing is lost and GitHub does all of it.
/// </summary>
public sealed class Relay : IDisposable
{
    public const string Table = "CREATE TABLE IF NOT EXISTS live_sent(room TEXT, k TEXT, h TEXT, chat TEXT, PRIMARY KEY(room,k)) WITHOUT ROWID; CREATE TABLE IF NOT EXISTS live_got(chat TEXT PRIMARY KEY, at TEXT);";
    private const int Size = 40, Most = 950_000, PerDay = 6000;
    private static readonly TimeSpan Age = TimeSpan.FromDays(7); // older chats travel with GitHub
    public static bool IsAddress(string a) => Regex.IsMatch(a, @"^https://[\w.-]+#[0-9a-f]{64}$") || AppPaths.IsTest && Regex.IsMatch(a, @"^http://127\.0\.0\.1:\d+#\w+$");

    private readonly Brain _b; private readonly string _url, _live, _room, _pass, _me, _who, _place, _shared; private readonly TeamCode _code;
    private readonly CancellationTokenSource _stop = new(); private readonly SemaphoreSlim _due = new(0), _say = new(1); private readonly Dictionary<int, TaskCompletionSource<string>> _wait = new();
    private ClientWebSocket? _ws; private volatile bool _ready; private bool _caught; private int _n; private long _at; private DateTime _heard, _rest = DateTime.MinValue; private string _born = "";
    /// <summary>Connected, and everything that waited there has arrived.</summary>
    public bool Ready => _ready;
    /// <summary>Which teammates have Pebbles open now, as their folder names.</summary>
    public string[] Here { get; private set; } = Array.Empty<string>();
    /// <summary>Whose chats came in, and how many messages are new.</summary>
    public event Action<string, int>? Got; public event Action? Changed;
    public bool IsHere(string name) => Here.Contains(_code.Name("person", TeamSync.Folder(name)));

    public static string Id(Brain b, string url) { var v = Teams.View(b, url); return $"{v.TeamLive}|{TeamCode.For(url)?.Check}|{v.TeamName}|{v.TeamAs}|{v.TeamProject}"; }
    /// <summary>Whether this team can use it now. Joining and new codes go through GitHub first.</summary>
    public static bool Can(Brain b, Team t) => t.Auto && IsAddress(t.Live) && !t.Join && !t.Renew && t.Project != "" && Share.Name(b.Settings().TeamName) != "" && TeamCode.For(t.Repo) != null;

    public Relay(Brain b, string url)
    {
        _b = b; _url = url; var v = Teams.View(b, url); _live = v.TeamLive; _code = TeamCode.For(url)!; _me = Share.Name(v.TeamName); _shared = v.TeamAs != "" ? v.TeamAs : v.TeamProject;
        _room = _code.Secret("live room"); _pass = _code.Secret("live pass"); _who = _code.Name("person", TeamSync.Folder(_me)); _place = _code.Name("project", TeamSync.Folder(_shared));
    }
    public void Start() => _ = Task.Run(Run);
    public void Dispose() { _stop.Cancel(); _ready = false; }
    /// <summary>A chat here has changed.</summary>
    public void Push() { if (_due.CurrentCount == 0) _due.Release(); }

    private async Task Run()
    {
        int wait = 1; bool told = false;
        while (!_stop.IsCancellationRequested)
        {
            try { if (DateTime.UtcNow >= _rest) { await Session(); wait = 1; told = false; } }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
            catch (Exception e) { if (!told) Log.Write(e); told = true; }
            finally { bool was = _ready; _ready = _caught = false; Here = Array.Empty<string>(); lock (_wait) { foreach (var w in _wait.Values) w.TrySetResult("closed"); _wait.Clear(); } _ws?.Dispose(); _ws = null; if (was) Changed?.Invoke(); }
            try { await Task.Delay(TimeSpan.FromSeconds(wait + Random.Shared.NextDouble()), _stop.Token); } catch (OperationCanceledException) { return; } wait = Math.Min(wait * 2, 120);
        }
    }

    private async Task Session()
    {
        var at = _live.Split('#'); var ws = _ws = new ClientWebSocket(); ws.Options.SetRequestHeader("Authorization", "Bearer " + _pass); ws.Options.SetRequestHeader("X-Pebbles-Gate", at[1]); ws.Options.SetRequestHeader("X-Pebbles-Who", _who); ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        using var life = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); using (var slow = CancellationTokenSource.CreateLinkedTokenSource(life.Token)) { slow.CancelAfter(20_000); await ws.ConnectAsync(new Uri("ws" + at[0][4..] + "/v1/" + _room), slow.Token); }
        _heard = DateTime.UtcNow; using (var c = _b.Open()) _at = Convert.ToInt64(Brain.One(c, "SELECT v FROM marks WHERE k=$k", ("$k", Mark)) ?? 0L);
        await Say(new { t = "get", s = _at }, null, life.Token); var push = Task.Run(() => Pushing(life.Token)); var batch = new List<(string, byte[])>();
        try
        {
            var buf = new byte[65536]; using var ms = new MemoryStream();
            while (true)
            {
                ms.SetLength(0); WebSocketReceiveResult r; do { r = await ws.ReceiveAsync(buf, life.Token); if (r.MessageType == WebSocketMessageType.Close) return; ms.Write(buf, 0, r.Count); if (ms.Length > 4_000_000) throw new InvalidDataException("A piece from the live server is too large."); } while (!r.EndOfMessage);
                _heard = DateTime.UtcNow; if (r.MessageType != WebSocketMessageType.Binary || ms.Length < 2) continue; var b = ms.ToArray(); int n = b[0] << 8 | b[1]; if (2 + n > b.Length) continue; using var j = JsonDocument.Parse(b.AsMemory(2, n)); var h = j.RootElement;
                switch (h.GetProperty("t").GetString())
                {
                    case "item":
                        var it = (h.GetProperty("k").GetString()!, b[(2 + n)..]); if (!_caught) { batch.Add(it); break; } Take(new() { it }); Seen(h.GetProperty("s").GetInt64()); break;
                    case "now":
                        var born = h.TryGetProperty("e", out var e) ? e.GetString() ?? "" : "";
                        if (Fresh(born)) { batch.Clear(); await Say(new { t = "get", s = 0 }, null, life.Token); break; } // the server was made anew
                        Take(batch); batch.Clear(); Seen(h.GetProperty("s").GetInt64()); if (h.GetProperty("more").GetBoolean()) await Say(new { t = "get", s = _at }, null, life.Token); else { _caught = _ready = true; Changed?.Invoke(); Push(); } break;
                    case "ok": if (_caught && h.GetProperty("s").GetInt64() is > 0 and var s) Seen(s); Answer(h.GetProperty("n").GetInt32(), ""); break;
                    case "no": Answer(h.GetProperty("n").GetInt32(), h.GetProperty("why").GetString() ?? "no"); break;
                    case "here": Here = h.GetProperty("who").EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != _who).ToArray(); Changed?.Invoke(); break;
                }
            }
        }
        finally { life.Cancel(); try { await push; } catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException or InvalidOperationException) { } }
    }
    private string Mark => "live|" + Room; private string Room => Teams.Tag(_url) + AppPaths.Hash(_live + _room + _me, 12);
    private void Seen(long s) { if (s <= _at) return; _at = s; using var c = _b.Open(); Brain.Exec(c, "INSERT OR REPLACE INTO marks VALUES($k,$v)", ("$k", Mark), ("$v", s)); }
    private bool Fresh(string born)
    {
        if (born == "" || born == _born) return false; using var c = _b.Open(); var k = "live-born|" + Room; 
        var now = BitConverter.ToInt64(SHA256.HashData(Encoding.ASCII.GetBytes(born))); var old = Brain.One(c, "SELECT v FROM marks WHERE k=$k", ("$k", k)); _born = born; if (old is long o && o == now) return false;
        Brain.Exec(c, "INSERT OR REPLACE INTO marks VALUES($k,$v)", ("$k", k), ("$v", now)); Brain.Exec(c, "DELETE FROM live_sent WHERE room=$r", ("$r", Room)); if (_at == 0) return false; _at = 0; Brain.Exec(c, "DELETE FROM marks WHERE k=$k", ("$k", Mark)); return true;
    }

    // ---- sending ----
    private async Task Say(object head, byte[]? d, CancellationToken stop)
    {
        var h = JsonSerializer.SerializeToUtf8Bytes(head); var o = new byte[2 + h.Length + (d?.Length ?? 0)]; o[0] = (byte)(h.Length >> 8); o[1] = (byte)h.Length; h.CopyTo(o, 2); d?.CopyTo(o, 2 + h.Length);
        await _say.WaitAsync(stop); try { await _ws!.SendAsync(o, WebSocketMessageType.Binary, true, stop); } finally { _say.Release(); }
    }
    private void Answer(int n, string why) { lock (_wait) if (_wait.Remove(n, out var t)) t.TrySetResult(why); }
    private async Task<Task<string>> Put(string k, byte[]? d, CancellationToken stop) { var t = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously); int n; lock (_wait) _wait[n = ++_n] = t; await Say(new { t = d == null ? "del" : "put", k, n }, d, stop); return t.Task; }

    private async Task Pushing(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            bool due = await _due.WaitAsync(40_000, stop); if (!_caught) continue;
            if (!due)
            {
                if (DateTime.UtcNow - _heard > TimeSpan.FromSeconds(100)) { _ws!.Abort(); return; }
                await _say.WaitAsync(stop); try { await _ws!.SendAsync(Encoding.ASCII.GetBytes("ping"), WebSocketMessageType.Text, true, stop); } finally { _say.Release(); } continue;
            }
            try { await SendNew(stop); } catch (Exception e) when (e is SqliteException or IOException) { Log.Write(e); }
        }
    }

    private async Task SendNew(CancellationToken stop)
    {
        var set = Teams.View(_b, _url); if (set.TeamLast == null) return; // someone who joined only receives, until they send something themselves
        var had = new Dictionary<string, (string H, string Chat)>(); using (var c = _b.Open()) { using var q = Brain.Cmd(c, "SELECT k,h,chat FROM live_sent WHERE room=$r", ("$r", Room)); using var r = q.ExecuteReader(); while (r.Read()) had[r.GetString(0)] = (r.GetString(1), r.GetString(2)); }
        var all = new TeamSync(_b, _url).Mine(set.TeamProject); var did = Steps.Count(_b); var share = new Share(_b); var day = "live-puts|" + DateTime.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        string K(string kind, string x) => $"{_place}/{_who}/{_code.Name("live " + kind, x)}.live";
        async Task Send(string chat, string mark, List<(string K, LivePiece P)> l, List<string> drop)
        {
            var rows = new List<(string K, string H)>(); var asked = new List<(string K, Task<string> T)>();
            foreach (var (k, p) in l) { p.By = _me; var d = _code.Shut(k, JsonSerializer.SerializeToUtf8Bytes(p)); if (d.Length > Most) continue; /* GitHub brings it */ var h = Convert.ToHexString(SHA256.HashData(d), 0, 12); if (had.TryGetValue(k, out var x) && x.H == h) continue; asked.Add((k, await Put(k, d, stop))); rows.Add((k, h)); if (asked.Count % 8 == 0) await asked[^8].T.WaitAsync(TimeSpan.FromSeconds(30), stop); }
            foreach (var k in drop) asked.Add((k, await Put(k, null, stop)));
            foreach (var (_, t) in asked) if (await t.WaitAsync(TimeSpan.FromSeconds(30), stop) is not "" and var why) { if (why == "limit") { _rest = DateTime.UtcNow.Date.AddDays(1).AddMinutes(Random.Shared.Next(1, 20)); _ws!.Abort(); } throw new IOException("The live server did not take a chat: " + why); }
            using var c = _b.Open(); using var tr = c.BeginTransaction(); void X(string sql, params (string, object?)[] a) { using var q = Brain.Cmd(c, sql, a); q.Transaction = tr; q.ExecuteNonQuery(); }
            foreach (var (k, h) in rows) X("INSERT OR REPLACE INTO live_sent VALUES($r,$k,$h,$c)", ("$r", Room), ("$k", k), ("$h", h), ("$c", chat)); foreach (var k in drop) X("DELETE FROM live_sent WHERE room=$r AND k=$k", ("$r", Room), ("$k", k));
            if (mark != "") X("INSERT OR REPLACE INTO live_sent VALUES($r,$k,$h,$c)", ("$r", Room), ("$k", "chat|" + chat), ("$h", mark), ("$c", chat)); X("INSERT INTO marks VALUES($k,$n) ON CONFLICT(k) DO UPDATE SET v=v+$n", ("$k", day), ("$n", asked.Count)); tr.Commit();
        }
        await Send("", "", new() { (K("who", _me), new() { Kind = "who", Login = Accounts.Login(), Key = TeamKeys.Public() }) }, new());
        var byChat = had.Where(x => x.Value.Chat != "" && !x.Key.StartsWith("chat|")).ToLookup(x => x.Value.Chat, x => x.Key); var keep = new HashSet<string>(); var since = DateTime.Now - Age;
        foreach (var c in all.OrderByDescending(c => c.Updated))
        {
            keep.Add(c.Id); if (c.Updated < since) continue; var mark = AppPaths.Hash($"{c.Count}|{Brain.D(c.Updated)}|{c.Title}|{did.GetValueOrDefault(c.Id)}|{_me}", 16); if (had.TryGetValue("chat|" + c.Id, out var m) && m.H == mark) continue;
            using (var db = _b.Open()) if (Convert.ToInt32(Brain.One(db, "SELECT v FROM marks WHERE k=$k", ("$k", day)) ?? 0) > PerDay) return; // the rest goes with GitHub
            var s = share.Make(c); if (s.Messages.Count == 0) { keep.Remove(c.Id); continue; } var l = new List<(string, LivePiece)>();
            for (int i = 0; i * Size < s.Messages.Count; i++) l.Add((K("part", $"{c.Id}/{i}"), new() { Kind = "part", Id = s.Id, Source = s.Source, Started = s.Started, Part = i, Messages = s.Messages.Skip(i * Size).Take(Size).ToList() }));
            foreach (var (slot, x) in Steps.Packs(_b, c.Id)) l.Add((K("did", $"{c.Id}/{slot}"), new() { Kind = "did", Id = s.Id, Slot = slot, Steps = x.Steps }));
            l.Add((K("head", c.Id), new() { Kind = "head", Id = s.Id, Source = s.Source, Title = s.Title, Started = s.Started, Updated = s.Updated, N = s.Messages.Count })); var ks = l.Select(x => x.Item1).ToHashSet(); await Send(c.Id, mark, l, byChat[c.Id].Where(k => !ks.Contains(k)).ToList());
        }
        // no longer shared: the others lose it too
        foreach (var id in byChat.Select(g => g.Key).Where(id => !keep.Contains(id)).ToList())
        {
            var head = K("head", id); if (had.TryGetValue("chat|" + id, out var m) && m.H == "gone") continue; await Send(id, "gone", new() { (head, new() { Kind = "gone", Id = id }) }, byChat[id].Where(k => k != head).ToList());
        }
    }

    // ---- receiving ----
    private void Take(List<(string K, byte[] D)> l)
    {
        var news = new Dictionary<string, int>(); if (l.Count == 0) return; var project = Teams.View(_b, _url).TeamProject; var tag = Teams.Tag(_url);
        using var c = _b.Open(); using (var t = c.BeginTransaction())
        {
            foreach (var (k, d) in l)
            {
                var at = k.Split('/'); if (at.Length != 3 || at[0] != _place || at[1] == _who || _code.Open(k, d) is not { } b) continue; LivePiece? p; try { p = JsonSerializer.Deserialize<LivePiece>(b); } catch (JsonException) { continue; }
                // the name inside must fit the folder it came in
                if (p == null || Share.Name(p.By ?? "") is not { Length: > 0 } by || _code.Name("person", TeamSync.Folder(by)) != at[1]) continue; if (p.Kind == "who") { TeamKeys.Learn(p.Login ?? "", p.Key ?? ""); continue; }
                news[by] = news.GetValueOrDefault(by) + One(c, t, p, by, project, tag);
            }
            t.Commit();
        }
        Sections.Update(_b, c); foreach (var (by, n) in news) Got?.Invoke(by, n);
    }
    private int One(SqliteConnection c, SqliteTransaction t, LivePiece p, string by, string project, string tag)
    {
        int X(string sql, params (string, object?)[] a) { using var q = Brain.Cmd(c, sql, a); q.Transaction = t; return q.ExecuteNonQuery(); }
        object? V(string sql, params (string, object?)[] a) { using var q = Brain.Cmd(c, sql, a); q.Transaction = t; return q.ExecuteScalar(); }
        var id = "t" + AppPaths.Hash($"{by}/{_shared}/{p.Id}", 10); int n = 0; string Day(string? s) => Brain.D(Brain.Time(s, out var x) ? x : DateTime.Now);
        if (p.Kind == "gone") { X("DELETE FROM steps WHERE chat=$i", ("$i", id)); X("DELETE FROM msgs WHERE chat=$i", ("$i", id)); X("DELETE FROM chats WHERE id=$i AND member<>''", ("$i", id)); X("DELETE FROM live_got WHERE chat=$i", ("$i", id)); return 0; }
        X("INSERT OR IGNORE INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,team) VALUES($i,$s,$i,'',$p,1,'',$a,$a,0,$m,'',$g)", ("$i", id), ("$s", Brain.First(p.Source ?? "", 30)), ("$p", project), ("$a", Day(p.Started)), ("$m", by), ("$g", tag)); X("INSERT OR REPLACE INTO live_got VALUES($i,$d)", ("$i", id), ("$d", Brain.D(DateTime.Now)));
        if (p.Kind == "head")
        {
            var up = Day(p.Updated); if (string.CompareOrdinal(V("SELECT updated FROM chats WHERE id=$i AND n>0", ("$i", id)) as string ?? "", up) > 0) return 0; // GitHub was newer
            X("UPDATE chats SET source=$s,title=$t,project=$p,team=$g,started=$a,updated=$u,n=$n WHERE id=$i", ("$i", id), ("$s", Brain.First(p.Source ?? "", 30)), ("$t", Brain.First(Scrubber.Clean(p.Title ?? ""), 120)), ("$p", project), ("$g", tag), ("$a", Day(p.Started)), ("$u", up), ("$n", p.N));
            X("DELETE FROM msgs WHERE chat=$i AND CAST(substr(k,$l) AS INTEGER)>=$n", ("$i", id), ("$l", id.Length + 2), ("$n", p.N)); return 0;
        }
        if (p.Kind == "part" && p.Part is >= 0 and < 1000)
        {
            int k = p.Part * Size; foreach (var m in (p.Messages ?? new()).Take(Size))
            {
                var key = $"{id}/{k++}"; var text = Scrubber.Clean((m.Text ?? "") is { Length: > 20000 } big ? big[..20000] : m.Text ?? ""); if (V("SELECT text FROM msgs WHERE k=$k", ("$k", key)) is string old) { if (old == text) continue; X("DELETE FROM msgs WHERE k=$k", ("$k", key)); } else n++;
                X("INSERT INTO msgs(chat,role,ts,text,k) VALUES($i,$r,$t,$x,$k)", ("$i", id), ("$r", m.Role is "user" or "note" ? m.Role : "ai"), ("$t", Day(m.Ts)), ("$x", text), ("$k", key));
            }
            if (p.Part == 0) X("UPDATE chats SET summary=$y WHERE id=$i", ("$i", id), ("$y", Brain.First(Scrubber.Clean(p.Messages?.FirstOrDefault(m => m.Role != "ai")?.Text ?? ""), 220))); return n;
        }
        if (p.Kind == "did" && p.Slot is { Length: 15 }) Services.Steps.ReceivePart(c, t, id, p.Slot, p.Steps ?? new()); return 0;
    }
}

/// <summary>Keeps a live connection for every team that has one.</summary>
public sealed class LiveTeams : IDisposable
{
    private readonly Brain _b; private readonly Dictionary<string, (string Id, Relay R)> _on = new(); private readonly object _l = new(); public LiveTeams(Brain b) => _b = b;
    /// <summary>Team, sender, new messages.</summary>
    public event Action<string, string, int>? Got; public event Action? Changed;
    /// <summary>Starts and stops connections as the settings say.</summary>
    public void Refresh()
    {
        var want = Teams.All(_b.Settings()).Where(t => Relay.Can(_b, t)).ToDictionary(t => t.Repo, t => Relay.Id(_b, t.Repo));
        lock (_l)
        {
            foreach (var k in _on.Keys.Where(k => !want.TryGetValue(k, out var id) || id != _on[k].Id).ToList()) { _on[k].R.Dispose(); _on.Remove(k); }
            foreach (var (k, id) in want) if (!_on.ContainsKey(k)) { var r = new Relay(_b, k); r.Got += (by, n) => Got?.Invoke(k, by, n); r.Changed += () => Changed?.Invoke(); _on[k] = (id, r); r.Start(); }
        }
    }
    public Relay? Of(string repo) { lock (_l) return _on.FirstOrDefault(x => Teams.Same(x.Key, repo)).Value.R; }
    public bool Ready(string repo) => Of(repo)?.Ready == true;
    public void Push() { lock (_l) foreach (var (_, r) in _on.Values) r.Push(); }
    public void Dispose() { lock (_l) { foreach (var (_, r) in _on.Values) r.Dispose(); _on.Clear(); } }
}
