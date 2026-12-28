using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>Someone can work with several teams. One is open on the Team page, in the Team fields of the settings; the others wait in the list and stay in sync too.</summary>
public static class Teams
{
    public static string Key(string u) => Regex.Replace(u.Trim().TrimEnd('/'), @"\.git(?=#|$)", "", RegexOptions.IgnoreCase).ToLowerInvariant();
    public static bool Same(string a, string b) => Key(a) == Key(b);
    private static readonly object Gate = new();

    private static Team Now(AppSettings s) => new() { Repo = s.TeamRepo, Project = s.TeamProject, As = s.TeamAs, Join = s.TeamJoin, Renew = s.TeamRenew, Auto = s.TeamAuto, Last = s.TeamLast, Some = s.TeamSome, Add = s.TeamAdd, Friends = s.TeamFriends, Live = s.TeamLive, Old = s.TeamOld };
    private static void Fill(AppSettings s, Team t) { s.TeamRepo = t.Repo; s.TeamProject = t.Project; s.TeamAs = t.As; s.TeamJoin = t.Join; s.TeamRenew = t.Renew; s.TeamAuto = t.Auto; s.TeamLast = t.Last; s.TeamSome = t.Some; s.TeamAdd = t.Add; s.TeamFriends = t.Friends; s.TeamLive = t.Live; s.TeamOld = t.Old; }

    public static List<Team> All(AppSettings s) => (s.TeamRepo.Trim() == "" ? new List<Team>() : new() { Now(s) }).Concat(s.Teams.Where(t => !Same(t.Repo, s.TeamRepo))).OrderBy(t => t.Project, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Opens another team, or an empty page for a new one. The one that was open keeps its place in the list.</summary>
    public static void Open(Brain b, string repo)
    {
        lock (Gate)
        {
            var s = b.Settings(); if (repo != "" && Same(repo, s.TeamRepo)) return; var next = s.Teams.FirstOrDefault(t => Same(t.Repo, repo));
            if (repo != "" && next == null) throw new InvalidOperationException("This team is not in the list any more.");
            s.Teams.RemoveAll(t => Same(t.Repo, repo) || Same(t.Repo, s.TeamRepo)); if (s.TeamRepo.Trim() != "") s.Teams.Add(Now(s)); Fill(s, next ?? new()); b.SaveSettings(s);
        }
    }
    /// <summary>Takes a team out of the list. Nothing on GitHub and no chat is deleted.</summary>
    public static void Leave(Brain b, string repo) { lock (Gate) { var s = b.Settings(); s.Teams.RemoveAll(t => Same(t.Repo, repo)); if (Same(s.TeamRepo, repo)) Fill(s, new()); b.SaveSettings(s); } }

    /// <summary>What belongs to one team in the database.</summary>
    public static string Tag(string repo) => AppPaths.Hash("team|" + Key(repo), 12);
    public static string Plain(string s) => Regex.Replace(s.ToLowerInvariant(), @"[\W_]", "");
    /// <summary>Until 2.16 a newly joined team could take over the project of the team before it, so chats of two teams mixed. Each gets its own project again.</summary>
    public static void Repair(Brain b)
    {
        lock (Gate)
        {
            var s = b.Settings(); var l = All(s); bool any = false;
            // chats received before 2.17 do not say from which team they came; where only one is possible, it is that one
            using (var c = b.Open()) foreach (var g in l.Where(t => t.Project != "").GroupBy(t => t.Project, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)) Brain.Exec(c, "UPDATE chats SET team=$t WHERE member<>'' AND team='' AND project=$p", ("$t", Tag(g.First().Repo)), ("$p", g.Key));
            foreach (var g in l.Where(t => t.Project != "").GroupBy(t => t.Project, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                foreach (var t in g.Where(t => t.As != "" && Plain(t.As) != Plain(t.Project)).ToList()) { any = true; t.Project = b.Projects().Select(p => p.Name).FirstOrDefault(n => !Topics.Is(n) && Plain(n) == Plain(t.As)) ?? t.As; t.Some = true; if (Same(t.Repo, s.TeamRepo)) Fill(s, t); }
            if (any) b.SaveSettings(s);
        }
    }

    // ---- what the user can do with a team ----
    private const string Own = "c.member='' AND c.source NOT IN ('GitHub','LinkedIn','Notes','Messages')";
    /// <summary>The user's own project that most likely means the same, also when it is spelled a little differently.</summary>
    public static (string Name, int Chats)? Like(Brain b, string name)
    {
        var want = Plain(name); if (want.Length < 3) return null;
        var l = b.List(Own).GroupBy(c => c.Project).Where(g => !Topics.Is(g.Key) && g.Key != Brain.Unsorted).Select(g => (Name: g.Key, Chats: g.Count(), P: Plain(g.Key))).Where(x => x.P != "").ToList();
        int Far(string p) => p == want ? 0 : p.Length >= 4 && want.Length >= 4 && (p.Contains(want) || want.Contains(p)) ? 1 : Steps(p, want) is var d && d <= Math.Max(1, Math.Min(p.Length, want.Length) / 4) ? 1 + d : 99;
        return l.Select(x => (x.Name, x.Chats, D: Far(x.P))).Where(x => x.D < 99).OrderBy(x => x.D).ThenByDescending(x => x.Chats).Select(x => ((string, int)?)(x.Name, x.Chats)).FirstOrDefault();
    }
    private static int Steps(string a, string b)
    {
        var d = Enumerable.Range(0, b.Length + 1).ToArray(); for (int i = 1; i <= a.Length; i++) { int last = d[0]; d[0] = i; for (int j = 1; j <= b.Length; j++) { int x = d[j]; d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), last + (a[i - 1] == b[j - 1] ? 0 : 1)); last = x; } } return d[^1];
    }
    /// <summary>Shares all chats of a project with the team, also later ones. Notes that wait in the team's old project come along.</summary>
    public static void ShareProject(Brain b, string repo, string project)
    {
        var was = View(b, repo).TeamProject; Change(b, repo, t => { t.Project = project; t.Some = false; if (t.As == "") t.As = was; });
        if (was != "" && was != project && b.List(Own + " AND c.project=$p", 1, ("$p", was)).Count == 0) { using var c = b.Open(); Brain.Exec(c, "UPDATE chats SET project=$n WHERE project=$o AND member='' AND source IN ('Notes','Messages')", ("$n", project), ("$o", was)); }
    }
    /// <summary>Sends one chat, whatever project it is in.</summary>
    public static void Send(Brain b, string repo, string chat) { var s = b.Settings(); if (s.TeamSkip.Remove(chat)) b.SaveSettings(s); Change(b, repo, t => { if (!t.Add.Contains(chat)) t.Add.Add(chat); }); }
    /// <summary>The user's own messages to a team are one chat of their own, so they travel, are found and reach the AI apps like any other.</summary>
    public static void Write(Brain b, string repo, string text)
    {
        text = Scrubber.Clean(text.Trim()); if (text == "") throw new InvalidOperationException("Write something first."); if (text.Length > 8000) text = text[..8000];
        var v = View(b, repo); var id = "m" + Tag(repo)[..9]; var now = Brain.D(DateTime.Now);
        using (var c = b.Open()) using (var t = c.BeginTransaction())
        {
            void X(string sql, params (string, object?)[] a) { using var q = Brain.Cmd(c, sql, a); q.Transaction = t; q.ExecuteNonQuery(); }
            X("INSERT OR IGNORE INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n) VALUES($i,'Messages',$i,'Messages to the team',$p,1,'',$d,$d,0)", ("$i", id), ("$p", v.TeamProject), ("$d", now));
            X("INSERT INTO msgs(chat,role,ts,text,k) VALUES($i,'user',$d,$x,$k)", ("$i", id), ("$d", now), ("$x", text), ("$k", $"{id}/{Guid.NewGuid():N}"));
            X("UPDATE chats SET updated=$d,n=n+1,summary=$s,project=$p WHERE id=$i", ("$i", id), ("$d", now), ("$s", Brain.First(text, 220)), ("$p", v.TeamProject)); t.Commit();
        }
        using (var c = b.Open()) Sections.Update(b, c); Change(b, repo, t => { if (!t.Add.Contains(id)) t.Add.Add(id); });
    }
    /// <summary>Everything received from one team.</summary>
    public static List<Chat> Received(Brain b, string repo) => b.List("c.member<>'' AND c.team=$t", 100000, ("$t", Tag(repo)));
    /// <summary>All messages of a team, both sides, oldest first.</summary>
    public static List<(string Who, DateTime At, string Text)> Talk(Brain b, string repo) => b.List("c.source='Messages' AND (c.team=$t AND c.member<>'' OR c.id=$i)", 100, ("$t", Tag(repo)), ("$i", "m" + Tag(repo)[..9])).SelectMany(c => b.Messages(c.Id).Select(m => (c.Member, m.Ts, m.Text))).OrderBy(x => x.Ts).ToList();

    /// <summary>One step from a name to a shared project: its own project here, its own private repository, the invitation, and the first sending.</summary>
    /// <param name="from">An existing project whose chats are shared, or empty for a new one.</param>
    /// <param name="single">Only chats the user picks one by one go out.</param>
    public static string Start(Brain b, string name, string from, string friend, string repo = "", bool single = false, bool hub = false)
    {
        friend = friend.Trim().TrimStart('@'); var a = new Accounts(b); if (friend != "") a.MustExist(friend); var project = from;
        if (project == "") { project = Brain.First(name, 60); project = b.Projects().FirstOrDefault(p => p.Name.Equals(project, StringComparison.OrdinalIgnoreCase) && !Topics.Is(p.Name))?.Name ?? b.NewProject(project, "", ""); }
        var shown = name.Trim() != "" ? Brain.First(name, 60) : project;
        if (!hub && All(b.Settings()).FirstOrDefault(t => t.Project.Equals(project, StringComparison.OrdinalIgnoreCase) && repo == "") is { } there) { Open(b, there.Repo); if (friend != "") Invite(b, there.Repo, friend); return there.Repo; }
        var targetUrl = repo;
        if (hub && repo == "")
        {
            var hubRepo = a.PlaceHub();
            targetUrl = hubRepo.Url + "#team/" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        }
        else
        {
            targetUrl = a.Place(shown, repo).Url + (repo.Contains('#') ? "#" + TeamSync.BranchOf(repo) : "");
        }
        var me = Accounts.Login();
        lock (Gate) { Open(b, ""); var s = b.Settings(); if (Share.Name(s.TeamName) == "") s.TeamName = me; Fill(s, new Team { Repo = targetUrl, Project = project, As = shown, Auto = true, Some = single }); b.SaveSettings(s); }
        if (friend != "") Invite(b, targetUrl, friend); return targetUrl;
    }
    public static string Invite(Brain b, string repo, string friend) { friend = friend.Trim().TrimStart('@'); var v = View(b, repo); var r = new Accounts(b).Invite(v.TeamAs != "" ? v.TeamAs : v.TeamProject, friend, repo); Change(b, repo, t => { if (!t.Friends.Contains(friend, StringComparer.OrdinalIgnoreCase)) t.Friends.Add(friend); }); return r.Note; }
    /// <summary>What to send to a friend. Pebbles reads the whole message, so nothing has to be picked out of it.</summary>
    public static string Letter(Brain b, string repo) { var v = View(b, repo); return $"Let's share our AI chats about {(v.TeamAs != "" ? v.TeamAs : v.TeamProject)}.\n1. Install Pebbles, or update it: {Updates.File}\n2. Copy this whole message. In Pebbles open Team, press \"Paste an invitation\" and then Join.\n\n{repo}\nCode: {new TeamSync(b).Code(repo)}\n\nKeep this message between us."; }
    /// <summary>Joins with a pasted message. The link says which team, the code opens it. A code alone is enough when only one team can be meant.</summary>
    public static string JoinWith(Brain b, string text)
    {
        var code = TeamCode.Read(text); var a = new Accounts(b); a.Use(null); var offers = a.Offers(); var mine = All(b.Settings()); string? repo = null;
        var br = Regex.Match(text, @"#(team/[A-Za-z0-9._-]+|pebbles-sync)(?![A-Za-z0-9._-])", RegexOptions.IgnoreCase);
        var frag = br.Success ? "#" + br.Groups[1].Value : "";
        foreach (var o in offers) if (text.Contains(o.Url, StringComparison.OrdinalIgnoreCase)) { repo = o.Url + frag; a.Join(o, repo); break; }
        repo ??= mine.FirstOrDefault(t => text.Contains(Regex.Replace(t.Repo.Trim().TrimEnd('/'), @"\.git(?=#|$)", ""), StringComparison.OrdinalIgnoreCase))?.Repo;
        if (repo == null && Regex.IsMatch(text.Replace(Updates.File, ""), @"github\.com/[\w.-]+/[\w.-]+", RegexOptions.IgnoreCase)) throw new Accounts.Problem($"GitHub has no invitation to this project for {Accounts.Login()}. Ask your friend to invite this GitHub name.");
        if (code == null) throw new Accounts.Problem("There is no complete team code in this. Copy the whole message again.");
        if (repo == null)
        {
            var need = mine.Where(t => TeamCode.For(t.Repo) == null).ToList(); var fresh = offers.Where(o => !mine.Any(t => Teams.Same(TeamSync.RemoteUrl(t.Repo), TeamSync.RemoteUrl(o.Url)))).ToList(); if (need.Count + fresh.Count != 1) throw new Accounts.Problem(need.Count + fresh.Count == 0 ? $"There is no invitation for {Accounts.Login()} yet." : "This fits more than one project. Paste the whole message, with its link.");
            if (need.Count == 1) repo = need[0].Repo; else { repo = fresh[0].Url + frag; a.Join(fresh[0], repo); }
        }
        TeamCode.Save(repo, code); Open(b, repo); return repo;
    }

    /// <summary>The settings as one team sees them, whether it is open or not.</summary>
    public static AppSettings View(Brain b, string? repo) { var s = b.Settings(); if (repo != null && !Same(repo, s.TeamRepo) && s.Teams.FirstOrDefault(t => Same(t.Repo, repo)) is { } t) Fill(s, t); return s; }
    /// <summary>Changes one team where it is now, even if the user opened another one meanwhile.</summary>
    public static void Change(Brain b, string? repo, Action<Team> edit)
    {
        lock (Gate)
        {
            var s = b.Settings(); if (repo == null || Same(repo, s.TeamRepo)) { var t = Now(s); edit(t); Fill(s, t); } else if (s.Teams.FirstOrDefault(t => Same(t.Repo, repo)) is { } p) edit(p); else return; b.SaveSettings(s);
        }
    }
}
