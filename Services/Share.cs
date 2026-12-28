using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

public class SharedChat
{
    public string Id { get; set; } = ""; public string Source { get; set; } = ""; public string Title { get; set; } = "";
    public string Started { get; set; } = ""; public string Updated { get; set; } = "";
    public List<SharedMsg> Messages { get; set; } = new();
    /// <summary>Sent in files of their own; see Steps.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<Step> Did { get; set; } = new();
}
public class SharedMsg { public string Role { get; set; } = ""; public string Ts { get; set; } = ""; public string Text { get; set; } = ""; }
public class SharePack { public string From { get; set; } = ""; public string Project { get; set; } = ""; public List<SharedChat> Chats { get; set; } = new(); }

/// <summary>What leaves this PC: only the chosen project's own chats, cleaned a second time. Never the profile, the vault, folders or other projects.</summary>
public class Share
{
    private readonly Brain _b; public Share(Brain b) => _b = b;

    public SharedChat Make(Chat c) => new()
    {
        Id = c.Id, Source = c.Source, Title = Scrubber.ForShare(c.Title), Started = Brain.D(c.Started), Updated = Brain.D(c.Updated),
        Messages = _b.Messages(c.Id).Where(m => m.Text != Sections.Locked).Select(m => new SharedMsg { Role = m.Role, Ts = Brain.D(m.Ts), Text = Scrubber.ForShare(m.Text) }).ToList()
    };

    public void Export(string path, string from, string project, IEnumerable<Chat> chats)
    {
        var pack = new SharePack { From = from, Project = project, Chats = chats.Select(Make).ToList() };
        var tmp = path + ".tmp";
        using (var z = new ZipArchive(File.Create(tmp), ZipArchiveMode.Create))
        {
            using (var s = z.CreateEntry("chats.json").Open()) JsonSerializer.Serialize(s, pack, Brain.Json);
            using var w = new StreamWriter(z.CreateEntry("READ ME.md").Open(), new UTF8Encoding(false));
            w.WriteLine($"# {project}\nShared by {from} from Pebbles. Open Pebbles, choose Team, then Open a shared file. The chats can also be read below.\n");
            foreach (var c in pack.Chats) { w.WriteLine($"\n# {c.Title}\n{c.Source}, {c.Started}\n"); foreach (var m in c.Messages) w.WriteLine($"## {m.Role}\n{m.Text}\n"); }
        }
        File.Move(tmp, path, true);
    }

    public (string From, string Project, int Chats) Import(string path)
    {
        using var z = ZipFile.OpenRead(path); var e = z.GetEntry("chats.json") ?? throw new InvalidDataException("This is not a Pebbles file.");
        if (e.Length > 300_000_000) throw new InvalidDataException("This file is too large.");
        using var s = e.Open(); var p = JsonSerializer.Deserialize<SharePack>(s, Brain.Json) ?? throw new InvalidDataException("This file is empty.");
        var from = Name(p.From); if (from == "") from = "Shared"; var project = Brain.First(p.Project, 80); if (project == "") project = "Shared project";
        return (from, project, Store(from, project, p.Chats, false));
    }

    public static string Name(string s) => Regex.Replace(s.Trim(), @"[^\p{L}\p{M}\p{N} _-]", "").Trim() is var n && n.Length > 40 ? n[..40] : n;

    /// <summary>Saves another person's chats. Their text is cleaned again and always carries their name.</summary>
    public int Store(string member, string project, List<SharedChat> chats, bool mirror, string? key = null, string team = "")
    {
        using var c = _b.Open(); using var t = c.BeginTransaction(); int n = 0; var keep = new HashSet<string>();
        int X(string sql, params (string, object?)[] a) { using var q = Brain.Cmd(c, sql, a); q.Transaction = t; return q.ExecuteNonQuery(); }
        var live = new HashSet<string>(); var ahead = new HashSet<string>(); using (var q = Brain.Cmd(c, "SELECT chat FROM live_got WHERE at>$d", ("$d", Brain.D(DateTime.Now.AddDays(-2))))) { q.Transaction = t; using var r = q.ExecuteReader(); while (r.Read()) live.Add(r.GetString(0)); }
        foreach (var s in chats)
        {
            var id = "t" + AppPaths.Hash($"{member}/{key ?? project}/{s.Id}", 10); keep.Add(id); var up = Brain.Time(s.Updated, out var u) ? Brain.D(u) : Brain.D(DateTime.Now);
            using (var q = Brain.Cmd(c, "SELECT updated||n FROM chats WHERE id=$i", ("$i", id))) { q.Transaction = t; if (q.ExecuteScalar() as string == up + s.Messages.Count) { X("UPDATE chats SET project=$p, team=$g WHERE id=$i AND (project<>$p OR team<>$g)", ("$p", project), ("$g", team), ("$i", id)); continue; } }
            // the live way was faster: what GitHub has is older, so it changes nothing
            if (live.Contains(id)) { string now; using (var q = Brain.Cmd(c, "SELECT updated FROM chats WHERE id=$i", ("$i", id))) { q.Transaction = t; now = q.ExecuteScalar() as string ?? ""; } if (string.CompareOrdinal(now, up) > 0) { ahead.Add(id); continue; } }
            X("DELETE FROM msgs WHERE chat=$i", ("$i", id)); X("DELETE FROM chats WHERE id=$i", ("$i", id));
            var first = s.Messages.FirstOrDefault(m => m.Role != "ai")?.Text ?? "";
            X("INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,team) VALUES($i,$s,$i,$t,$p,1,'',$a,$u,$n,$m,$y,$g)", ("$g", team),
                ("$i", id), ("$s", Brain.First(s.Source, 30)), ("$t", Brain.First(Scrubber.Clean(s.Title), 120)), ("$p", project), ("$a", Brain.Time(s.Started, out var st) ? Brain.D(st) : up), ("$u", up), ("$n", s.Messages.Count), ("$m", member), ("$y", Brain.First(Scrubber.Clean(first), 220)));
            int k = 0; foreach (var m in s.Messages.Take(20000))
                X("INSERT OR IGNORE INTO msgs(chat,role,ts,text,k) VALUES($i,$r,$t,$x,$k)", ("$i", id), ("$r", m.Role is "user" or "note" ? m.Role : "ai"), ("$t", Brain.Time(m.Ts, out var mt) ? Brain.D(mt) : up), ("$x", Scrubber.Clean(m.Text.Length > 20000 ? m.Text[..20000] : m.Text)), ("$k", $"{id}/{k++}"));
            n++;
        }
        foreach (var s in chats) if (key != null && "t" + AppPaths.Hash($"{member}/{key}/{s.Id}", 10) is var sid && !ahead.Contains(sid) && Steps.Receive(c, t, sid, s.Did)) n++;
        if (mirror)
        {
            var old = new List<string>(); using (var q = Brain.Cmd(c, "SELECT id FROM chats WHERE member=$m AND team=$g", ("$m", member), ("$g", team))) { q.Transaction = t; using var r = q.ExecuteReader(); while (r.Read()) if (!keep.Contains(r.GetString(0)) && !live.Contains(r.GetString(0))) old.Add(r.GetString(0)); }
            foreach (var id in old) { X("DELETE FROM steps WHERE chat=$i", ("$i", id)); X("DELETE FROM msgs WHERE chat=$i", ("$i", id)); X("DELETE FROM chats WHERE id=$i", ("$i", id)); }
        }
        t.Commit(); Sections.Update(_b, c); return n;
    }
}

/// <summary>
/// Shares one project through a private Git repository, on a branch of its own ("pebbles-sync") and in a separate copy.
/// The user's code folder and code branches are never touched. Each person only writes inside their own folder, so nothing can clash.
/// </summary>
public class TeamSync
{
    private const string Branch = "pebbles-sync";
    private readonly Brain _b; private readonly Share _s; private readonly string? _team;
    /// <param name="team">The repository of the team to work on. Without it, the one open on the Team page.</param>
    public TeamSync(Brain b, string? team = null) { _b = b; _s = new Share(b); _team = team; }
    public class Problem : Exception { public Problem(string m) : base(m) { } }
    /// <summary>The chats there are locked with a code this PC does not have.</summary>
    public class NeedCode : Problem { public NeedCode(string m) : base(m) { } }
    /// <summary>GitHub wants the user to sign in. A window for that opens only when the user asked for it.</summary>
    public class NeedSignIn : Problem { public NeedSignIn() : base("GitHub wants you to sign in once more.") { } }
    /// <summary>The user is waiting, so Git may open the sign-in window. Never set for work in the background.</summary>
    public bool Ask { get; init; }
    /// <summary>How much the last sync wrote for sending.</summary>
    public long Bytes { get; private set; }
    [ThreadStatic] private static bool _ask;
    public record Report(int Sent, int Received, List<string> People, List<string> Elsewhere);

    public static string BranchOf(string u) => Regex.Match(u ?? "", @"#([A-Za-z0-9][A-Za-z0-9._/-]*)$") is { Success: true } m && !m.Groups[1].Value.Contains("..") ? m.Groups[1].Value : "pebbles-sync";
    public static string RemoteUrl(string u)
    {
        var raw = (u ?? "").Split('#')[0].Trim().Trim('"');
        if (Regex.Match(raw, @"^(?:https?://)?(?:www\.)?github\.com/([\w.-]+)/([\w.-]+?)(?:\.git)?(?:/.*)?$", RegexOptions.IgnoreCase) is { Success: true } m) return $"https://github.com/{m.Groups[1].Value}/{m.Groups[2].Value}.git";
        if (Regex.IsMatch(raw, @"^https?://[^/]*@")) throw new Problem("Remove the user name or key from the link. Git signs in on its own.");
        return Regex.IsMatch(raw, @"^(https://|ssh://|git@)") || Directory.Exists(raw) ? raw : throw new Problem("Paste a link like https://github.com/name/repo");
    }
    public static string CleanUrl(string u) => RemoteUrl(u) + (u != null && u.Contains('#') ? "#" + BranchOf(u) : "");

    public List<Chat> Mine(string project)
    {
        var set = Teams.View(_b, _team); var skip = set.TeamSkip; var add = set.TeamAdd; var l = set.TeamSome ? new() : _b.List("c.project=$p AND c.member='' AND c.source NOT IN ('GitHub','LinkedIn','Messages')", 100000, ("$p", project));
        // what was sent one by one comes along, from any project; messages to other teams never do
        foreach (var id in add) if (!l.Any(c => c.Id == id) && _b.List("c.id=$i AND c.member=''", 1, ("$i", id)).FirstOrDefault() is { } one) l.Add(one); return l.Where(c => !skip.Contains(c.Id)).ToList();
    }

    public static bool HasGit() { try { return Git(null, 10, "--version").Code == 0; } catch (Problem) { return false; } }

    private static readonly Dictionary<string, DateTime> Checked = new();
    /// <summary>Private means: Git without any sign-in cannot see it. Anything unclear counts as not safe.</summary>
    public static void MustBePrivate(string url)
    {
        if (Directory.Exists(url)) return; // a folder on this PC or network
        lock (Checked) if (Checked.TryGetValue(url, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(5)) return; // syncing often must not ask GitHub the same thing each time
        var web = Regex.Replace(url, @"^(?:ssh://)?git@([^:/]+)[:/]", "https://$1/");
        if (web.StartsWith("ssh://")) throw new Problem("Use the https link of the repository, so Pebbles can check that it is private.");
        const string unsure = "Could not check whether the repository is private, so nothing was sent. Check the internet connection and try again.";
        using var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(45) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Pebbles/2.0");
        int Ask(string u) { try { using var r = h.Send(new(System.Net.Http.HttpMethod.Get, u), System.Net.Http.HttpCompletionOption.ResponseHeadersRead); return (int)r.StatusCode; } catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException) { return 0; } }
        // GitHub answers this at once; when it is busy, or for other hosts, ask the way Git does
        int code = Regex.Match(web, @"^https://github\.com/([\w.-]+)/([\w.-]+?)(?:\.git)?$", RegexOptions.IgnoreCase) is { Success: true } g ? Ask($"https://api.github.com/repos/{g.Groups[1].Value}/{g.Groups[2].Value}") : -1;
        if (code is not (200 or 404)) code = Ask(web.TrimEnd('/') + "/info/refs?service=git-upload-pack");
        if (code == 200) throw new Problem("This repository is public. Anyone could read your chats, so nothing was sent. Make it private on GitHub first.");
        if (code is not (401 or 403 or 404)) throw new Problem(unsure); lock (Checked) Checked[url] = DateTime.UtcNow;
    }

    /// <summary>A quick look, without sending or fetching chats: did either side change since the last sync?</summary>
    /// <param name="receive">Only look at the other side, for a team this user has joined but does not send to yet.</param>
    /// <param name="mine">Only this side, which needs no internet.</param>
    public bool Changed(bool receive = false, bool mine = false)
    {
        var set = Teams.View(_b, _team); var me = Share.Name(set.TeamName); if (set.TeamRepo.Trim() == "" || me == "") return false;
        var branch = BranchOf(set.TeamRepo);
        var dir = Dir(CleanUrl(set.TeamRepo), me); var seen = Path.Combine(dir, ".git", "pebbles-seen"); if (!Directory.Exists(Path.Combine(dir, ".git"))) return true; if (!receive && (!File.Exists(seen) || File.ReadAllText(seen) != Mark(Mine(set.TeamProject), set))) return true;
        if (mine) return false; var there = Git(dir, 60, "ls-remote", "origin", "refs/heads/" + branch); if (there.Code != 0 && Signed(there.Err)) throw new NeedSignIn(); if (there.Code != 0 || receive && there.Out.Trim() == "") return false; // offline or nothing there: look again later
        var now = there.Out.Split('\t')[0].Trim(); if (!receive) return Git(dir, 20, "rev-parse", "HEAD").Out.Trim() != now;
        var got = Path.Combine(dir, ".git", "pebbles-got"); return !File.Exists(got) || File.ReadAllText(got) != now + "4" + TeamCode.For(set.TeamRepo)?.Check; // fetched is not enough: without the code nothing was read
    }
    private static string Dir(string url, string me) => Path.Combine(AppPaths.Data, "team", AppPaths.Hash(url + "|" + me));
    private string Mark(List<Chat> chats, AppSettings set) { var did = Steps.Count(_b); return AppPaths.Hash("5|" + (Relay.IsAddress(set.LiveServer) ? set.LiveServer : "") + "|" + (TeamCode.For(set.TeamRepo)?.Check ?? "") + "|" + set.TeamProject + "|" + set.TeamAs + "|" + string.Join(";", chats.OrderBy(c => c.Id).Select(c => $"{c.Id},{c.Count},{Brain.D(c.Updated)},{c.Title},{did.GetValueOrDefault(c.Id)}")), 32); }

    /// <param name="receive">Only fetch the teammate's chats. Nothing of this user is sent.</param>
    public Report Sync(bool receive = false)
    {
        Report? rep = null; Exception? err = null;
        if (!AppPaths.Locked("team", 1000, () => { _ask = Ask; try { rep = Work(receive); } catch (Exception e) { err = e; } finally { _ask = false; } })) throw new Problem("A sync is already running.");
        if (err != null) throw err is Problem ? err : new Problem("Sync stopped: " + Brain.First(err.Message, 200));
        return rep!;
    }

    private Report Work(bool receive)
    {
        var set = Teams.View(_b, _team); if (set.TeamRepo.Trim() == "") throw new Problem("Invite a teammate first. If someone invited you, press \"I was invited\"."); var url = CleanUrl(set.TeamRepo); var remote = RemoteUrl(set.TeamRepo); var branch = BranchOf(set.TeamRepo); var me = Share.Name(set.TeamName); var project = set.TeamProject; var shared = set.TeamAs != "" ? set.TeamAs : project;
        if (me == "") throw new Problem("Write your name under More options, so your teammate knows whose chats these are."); if (project == "" && !set.TeamJoin) throw new Problem("Choose a project first.");
        if (!HasGit()) throw new Problem("Git is missing. Install Pebbles again with Pebbles-Setup.exe, or get Git from git-scm.com.");
        MustBePrivate(remote);
        var dir = Dir(url, me); var hooks = Path.Combine(AppPaths.Data, "team", "no-hooks"); Directory.CreateDirectory(hooks);
        Git.Result G(int sec, params string[] a) => Git(dir, sec, new[] { "-c", "core.hooksPath=" + hooks, "-c", "core.symlinks=false", "-c", "core.autocrlf=false", "-c", "core.longpaths=true" }.Concat(a).ToArray());
        void Must(Git.Result r) { if (r.Code != 0) throw Fail(r.Err); }
        if (!Directory.Exists(Path.Combine(dir, ".git"))) { Directory.CreateDirectory(dir); Must(G(20, "init", "-q")); Must(G(20, "remote", "add", "origin", remote)); }

        var mine = new List<Chat>(); var code = TeamCode.For(url); var older = new List<string>();
        for (int attempt = 1; ; attempt++)
        {
            var f = G(180, "fetch", "-q", "--depth", "1", "origin", $"+refs/heads/{branch}:refs/remotes/origin/{branch}");
            bool exists = f.Code == 0; if (!exists && !f.Err.Contains("couldn't find remote ref", StringComparison.OrdinalIgnoreCase)) throw Fail(f.Err);
            if (exists) { Must(G(60, "checkout", "-q", "-f", "-B", branch, "origin/" + branch)); Must(G(60, "clean", "-fdq")); }
            else { G(20, "symbolic-ref", "HEAD", "refs/heads/" + branch); G(20, "rm", "-rfq", "--cached", "."); }

            var lockFile = Path.Combine(dir, "pebbles", "lock.json"); bool fresh = false;
            if (File.Exists(lockFile))
            {
                string check; try { check = JsonDocument.Parse(File.ReadAllText(lockFile)).RootElement.GetProperty("Check").GetString() ?? ""; } catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw new Problem("The lock file in the repository is damaged, so nothing was sent. Ask your teammate before you go on."); }
                if (code == null || check != code.Check && !set.TeamRenew) if (TeamKeys.Take(Path.Combine(dir, "pebbles", "for"), url, check) is { } given) TeamCode.Save(url, code = given); // a friend who knows this PC left it here
                if (code == null) throw new NeedCode("These chats are locked. Paste your friend's invitation, or only the team code in it.");
                if (check != code.Check) { if (set.TeamRenew) fresh = true; else throw new NeedCode("The team code was changed. Ask your friend for a new invitation and paste it."); }
            }
            else if (receive) { if (!exists) return new(0, 0, new(), new()); throw new Problem("Your teammate has not synced with Pebbles 2.9 or newer yet. Ask them to update and press Sync now."); }
            // only one side makes the code; whoever was invited waits for it
            else if (set.TeamJoin && code == null) throw new NeedCode("Enter the team code from your teammate first.");
            else { if (code == null) TeamCode.Save(url, code = TeamCode.New()); fresh = true; }
            if (fresh)
            {
                // what older versions left there could be read by anyone with access, so this branch starts again without it
                G(20, "branch", "-q", "-D", "pebbles-new"); G(20, "checkout", "-q", "--orphan", "pebbles-new"); G(60, "rm", "-rfq", "--cached", "."); if (Directory.Exists(Path.Combine(dir, "pebbles"))) Wipe(Path.Combine(dir, "pebbles"));
                Directory.CreateDirectory(Path.Combine(dir, "pebbles")); File.WriteAllText(lockFile, JsonSerializer.Serialize(new { Version = 2, code!.Check, Note = "Locked by Pebbles. The team code is not stored here." }, Brain.Json));
            }
            older = Directory.EnumerateFiles(Path.Combine(dir, "pebbles"), "who.json", SearchOption.AllDirectories).ToList();

            if (set.TeamJoin)
            {
                // take over the name the teammate gave the project, so nobody has to rename anything
                if (Others(dir, me, code!).Select(o => o.Project).FirstOrDefault() is not { } theirs) { if (receive) return new(0, 0, new(), new()); throw new Problem("Your teammate has not synced yet. Ask them to press Sync now, then try again."); }
                shared = theirs; if (project == "") project = _b.Projects().Select(p => p.Name).FirstOrDefault(n => !Topics.Is(n) && Teams.Plain(n) == Teams.Plain(theirs)) ?? theirs;
                Teams.Change(_b, _team, t => { t.As = shared; t.Project = project; t.Join = false; }); set.TeamAs = shared; set.TeamProject = project; set.TeamJoin = false;
            }
            if (receive) { if (!exists) return new(0, 0, new(), new()); break; }
            mine = Mine(project); string p1 = code!.Name("project", Folder(shared)), p2 = code.Name("person", Folder(me)), place = $"{p1}/{p2}/"; var share = Path.Combine(dir, "pebbles", p1, p2); var who = Path.Combine(share, "who.bin");
            if (File.Exists(who) && Who(code, dir, who) is { } w && w.Pc != Pc()) throw new Problem($"Someone else already uses the name {me} in this project. Choose another name.");
            Directory.CreateDirectory(share); var keep = new HashSet<string> { "who.bin" };
            void Put(string name, byte[] data) { var to = Path.Combine(share, name); var b = code.Shut(place + name, data); if (!File.Exists(to) || !File.ReadAllBytes(to).AsSpan().SequenceEqual(b)) { File.WriteAllBytes(to, b); Bytes += b.Length; } }
            Put("who.bin", JsonSerializer.SerializeToUtf8Bytes(new Person { Name = me, Project = shared, Pc = Pc(), Login = Accounts.Login(), Key = TeamKeys.Public(), Live = true, Relay = Relay.IsAddress(set.LiveServer) ? set.LiveServer : "" })); TeamKeys.Give(Path.Combine(dir, "pebbles", "for"), url, code, set.TeamFriends);
            foreach (var c in mine.ToList()) { var m = _s.Make(c); if (m.Messages.Count == 0) { mine.Remove(c); continue; } var f2 = code.Name("chat", c.Id) + ".bin"; keep.Add(f2); Put(f2, JsonSerializer.SerializeToUtf8Bytes(m)); foreach (var (part, did) in Steps.Packs(_b, c.Id)) { var f3 = code.Name("steps", c.Id + "/" + part) + ".part"; keep.Add(f3); Put(f3, JsonSerializer.SerializeToUtf8Bytes(did)); } }
            foreach (var old in Directory.EnumerateFiles(share)) if (!keep.Contains(Path.GetFileName(old))) File.Delete(old);
            Must(G(60, "add", "-A", "--", "pebbles"));
            if (G(30, "diff", "--cached", "--quiet").Code != 0)
            {
                Must(G(60, "-c", "user.name=Pebbles", "-c", "user.email=pebbles@localhost", "-c", "commit.gpgsign=false", "commit", "-q", "-m", fresh ? "Pebbles: locked with a new team code" : "Pebbles: chats updated"));
                // a new start replaces the branch, but only if nobody pushed in between
                var p = fresh && exists ? G(300, "push", "-q", $"--force-with-lease=refs/heads/{branch}:{G(20, "rev-parse", "origin/" + branch).Out.Trim()}", "origin", $"HEAD:refs/heads/{branch}") : G(300, "push", "-q", "origin", $"HEAD:refs/heads/{branch}");
                if (p.Code != 0)
                {
                    // the teammate pushed at the same moment: take their version and add ours again
                    if (attempt < 5 && Regex.IsMatch(p.Err, "rejected|non-fast-forward|fetch first|cannot lock ref|failed to update ref|stale info", RegexOptions.IgnoreCase)) { Thread.Sleep(300 * attempt); continue; }
                    throw Fail(p.Err);
                }
            }
            break;
        }

        if (set.TeamRenew) { Teams.Change(_b, _team, t => t.Renew = false); set.TeamRenew = false; }
        int got = 0; var servers = new List<string> { set.LiveServer }; bool slow = false; var people = new List<string>(); var root = Path.Combine(dir, "pebbles", code!.Name("project", Folder(shared)));
        foreach (var d in Directory.Exists(root) ? Directory.EnumerateDirectories(root) : Array.Empty<string>())
        {
            var chats = new List<SharedChat>(); var p = Who(code, dir, Path.Combine(d, "who.bin")); var name = p?.Name ?? "";
            if (name == "" || name.Equals(me, StringComparison.OrdinalIgnoreCase)) continue; bool whole = true; TeamKeys.Learn(p!.Login, p.Key); servers.Add(p.Relay); slow |= !p.Live;
            foreach (var f in Directory.EnumerateFiles(d, "*.bin").Where(f => !f.EndsWith("who.bin")))
                try { if (new FileInfo(f).Length < 50_000_000 && code.Open(Place(dir, f), File.ReadAllBytes(f)) is { } b) chats.Add(JsonSerializer.Deserialize<SharedChat>(b)!); else whole = false; } catch (JsonException) { whole = false; }
            // what the AI did there; older versions do not look at these files
            var by = chats.GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First()); foreach (var f in Directory.EnumerateFiles(d, "*.part"))
                try { if (new FileInfo(f).Length < 20_000_000 && code.Open(Place(dir, f), File.ReadAllBytes(f)) is { } b && JsonSerializer.Deserialize<SharedSteps>(b) is { Chat: not null, Steps: not null } did && by.TryGetValue(did.Chat, out var to)) to.Did.AddRange(did.Steps); } catch (JsonException) { }
            got += _s.Store(name, project, chats, whole, shared, Teams.Tag(set.TeamRepo)); people.Add(name);
        }
        // everybody picks the same one, without asking each other
        var server = servers.Where(Relay.IsAddress).Order(StringComparer.Ordinal).FirstOrDefault() ?? ""; Teams.Change(_b, _team, t => { t.Last = receive ? null : DateTime.Now; t.Live = server; t.Old = slow; }); if (!receive) File.WriteAllText(Path.Combine(dir, ".git", "pebbles-seen"), Mark(mine, set)); File.WriteAllText(Path.Combine(dir, ".git", "pebbles-got"), G(20, "rev-parse", "HEAD").Out.Trim() + "4" + code.Check);
        // a teammate under another project name would otherwise stay invisible without any hint
        var other = Others(dir, me, code).Where(o => !people.Contains(o.Name) && Folder(o.Project) != Folder(shared)).Select(o => $"{o.Name} shares \"{o.Project}\"").ToList();
        // unlocked chats could have been put there by anyone who got into the account, so they are not read
        if (older.Count > 0) other.Add("A teammate still uses an older Pebbles, whose chats are not locked and not read. Ask them to update");
        return new(mine.Count, got, people, other);
    }

    public bool DeleteBranch(string repoUrl)
    {
        var remote = RemoteUrl(repoUrl); var branch = BranchOf(repoUrl); if (branch == Branch) return false;
        MustBePrivate(remote);
        var res = Git(null, 60, "push", remote, "--delete", branch);
        return res.Code == 0 || res.Err.Contains("remote ref does not exist", StringComparison.OrdinalIgnoreCase);
    }
    private record Person { public string Name { get; init; } = ""; public string Project { get; init; } = ""; public string Pc { get; init; } = ""; public string Login { get; init; } = ""; public string Key { get; init; } = ""; public bool Live { get; init; } public string Relay { get; init; } = ""; } // not in brackets: hiding names in the release changes those
    private static string Place(string dir, string file) => Path.GetRelativePath(Path.Combine(dir, "pebbles"), file).Replace('\\', '/');
    private static Person? Who(TeamCode code, string dir, string file) { try { return File.Exists(file) && code.Open(Place(dir, file), File.ReadAllBytes(file)) is { } b && JsonSerializer.Deserialize<Person>(b) is { Name: not null, Project: not null } p ? p with { Name = Share.Name(p.Name), Login = p.Login ?? "", Key = p.Key ?? "", Relay = p.Relay ?? "", Project = Brain.First(p.Project, 60) } : null; } catch (JsonException) { return null; } }
    private static void Wipe(string d) { foreach (var f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(d, true); }
    /// <summary>Makes a new code, for when a code or a teammate's PC fell into wrong hands. The next sync locks everything again. The code is then handed out by hand, so a lost PC does not get it by itself.</summary>
    public string Renew() { var s = _b.Settings(); if (s.TeamRepo.Trim() == "") throw new Problem("There is no team yet."); var c = TeamCode.New(); TeamCode.Save(s.TeamRepo, c); s.TeamRenew = true; s.TeamFriends = new(); _b.SaveSettings(s); return c.Text; }
    /// <summary>The code to give to the teammate. Made here if there is none yet.</summary>
    public string Code(string url) { if (TeamCode.For(url) is { } c) return c.Text; c = TeamCode.New(); TeamCode.Save(url, c); return c.Text; }

    private static List<(string Name, string Project)> Others(string dir, string me, TeamCode code)
    {
        var l = new List<(string, string)>(); var root = Path.Combine(dir, "pebbles"); if (!Directory.Exists(root)) return l;
        foreach (var f in Directory.EnumerateFiles(root, "who.bin", SearchOption.AllDirectories).Order()) if (Who(code, dir, f) is { } w && w.Name != "" && w.Project != "" && !w.Name.Equals(me, StringComparison.OrdinalIgnoreCase)) l.Add((w.Name, w.Project));
        return l;
    }
    internal static string Folder(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-') is { Length: > 0 } x && Regex.IsMatch(s, @"^[\x00-\x7F]*$") ? x : "p" + AppPaths.Hash(s.ToLowerInvariant(), 10);
    private static string Pc() => AppPaths.Hash("pebbles-pc|" + Environment.MachineName + "|" + AppPaths.Data.ToLowerInvariant(), 16);

    private static bool Signed(string err) => Regex.IsMatch(err, "Authentication failed|could not read (?:Username|Password)|terminal prompts|interactivity", RegexOptions.IgnoreCase);
    private static Problem Fail(string err) => Signed(err) ? new NeedSignIn() : new Problem(Explain(err));
    private static string Explain(string err)
    {
        if (Regex.IsMatch(err, "not found|does not exist", RegexOptions.IgnoreCase)) return "GitHub cannot find this repository for your account. Check the link, and ask the owner to add you under Settings, Collaborators.";
        if (Regex.IsMatch(err, "403|denied", RegexOptions.IgnoreCase)) return "Your GitHub account may read this repository but not write to it. Ask the owner for write access.";
        if (Regex.IsMatch(err, "Authentication|could not read Username|terminal prompts", RegexOptions.IgnoreCase)) return "GitHub sign-in did not finish. Press Sync again and sign in when the browser opens.";
        if (Regex.IsMatch(err, "resolve host|timed out|unable to access|Connection", RegexOptions.IgnoreCase)) return "Could not reach GitHub. Check the internet connection.";
        return "Git reported: " + Brain.First(Scrubber.Clean(err), 200);
    }

    private static Git.Result Git(string? dir, int seconds, params string[] args)
    {
        var i = new ProcessStartInfo(Services.Git.Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = dir ?? AppPaths.Data };
        foreach (var k in i.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList()) i.Environment.Remove(k);
        i.Environment["GIT_TERMINAL_PROMPT"] = "0"; i.Environment["LC_ALL"] = "C"; if (!_ask) i.Environment["GCM_INTERACTIVE"] = "never";
        foreach (var a in Services.Git.SignIn().Concat(args)) i.ArgumentList.Add(a);
        Process p; try { p = Process.Start(i)!; } catch (System.ComponentModel.Win32Exception) { throw new Problem("Git is missing. Install Pebbles again with Pebbles-Setup.exe, or get Git from git-scm.com."); }
        using (p)
        {
            p.StandardInput.Close(); var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(seconds * 1000)) { p.Kill(true); return new(-1, "", "timed out"); }
            return new(p.ExitCode, o.Result, e.Result);
        }
    }
}
public static class Git
{
    public record Result(int Code, string Out, string Err);
    private static readonly string Own = Path.Combine(AppContext.BaseDirectory, "git", "cmd", "git.exe");
    /// <summary>The installer brings its own Git, so nobody has to install one. A developer build uses the one in Windows.</summary>
    public static string Exe => File.Exists(Own) ? Own : "git";
    /// <summary>Uses the Windows sign-in window for GitHub, and the account chosen in Pebbles when this PC knows several.</summary>
    public static IEnumerable<string> SignIn()
    {
        if (File.Exists(Own)) { yield return "-c"; yield return "credential.helper="; yield return "-c"; yield return "credential.helper=manager"; }
        if (!OperatingSystem.IsWindows()) yield break; // Mac and Linux: the sign-in that Git already uses there
        // GitHub CLI can take over the sign-in for github.com, but it knows one account only and never opens a window
        yield return "-c"; yield return "credential.https://github.com.helper="; yield return "-c"; yield return "credential.https://github.com.helper=manager";
        if (Accounts.Login() is { Length: > 0 } u && !Accounts.Testing) { yield return "-c"; yield return "credential.https://github.com.username=" + u; }
    }
}
