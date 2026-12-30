using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Pebbles.Services;

namespace Pebbles;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // some Windows regions write 02.36 instead of 02:36, and another PC could not read that
        var c = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.CurrentCulture.Clone(); c.DateTimeFormat.TimeSeparator = ":"; System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = c;
        if (Browser.IsCall(args)) return Browser.Serve(args);
        if (args.Contains("--mcp")) { int n = Array.IndexOf(args, "--app"); McpServer.Run(n >= 0 && n + 1 < args.Length ? args[n + 1] : ""); return 0; }
        if (args.Length > 0 && args[0].StartsWith("--") && args[0] != "--background") return Command(args);
        using var one = new Mutex(true, @"Local\PebblesWindow-" + AppPaths.Hash(AppPaths.Data.ToLowerInvariant()), out bool first);
#if CROSS // named signals exist only on Windows
        if (!first) { File.WriteAllText(Cross.Shortcut.Word, "show"); return 0; }
#else
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PebblesShow-" + AppPaths.Hash(AppPaths.Data.ToLowerInvariant()));
        if (!first) { show.Set(); return 0; }
#endif
#if CROSS
        return Cross.CrossApp.Start(args);
#else
        var app = new App { ShowSignal = show }; app.InitializeComponent(); return app.Run();
#endif
    }

    // Small command line, used for tests and automation. The vault is not reachable here.
    private static int Command(string[] a)
    {
        var o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        try
        {
            var b = new Brain();
            switch (a[0])
            {
                case "--test-usb" when AppPaths.IsTest: UsbInbox.Verify(b); o.WriteLine("PASS USB integrity, deduplication, personal scope, sealed record, log"); return 0;
                case "--test-feature" when AppPaths.IsTest: { var fg = CodeGraph.Read(a[1]); var fw = System.Diagnostics.Stopwatch.StartNew(); o.WriteLine(fg.FeatureText(string.Join(' ', a.Skip(2)))); o.WriteLine($"ms {fw.ElapsedMilliseconds}"); return 0; }
                case "--test-graph" when AppPaths.IsTest: { var gw = System.Diagnostics.Stopwatch.StartNew(); if (a.Length > 2 && a[2] == "slow") CodeGraph.Slow = x => { lock (o) { o.WriteLine(x); o.Flush(); } }; var gg = CodeGraph.Read(a[1]); if (a.Length > 2 && a[2] == "all") { foreach (var x in gg.Fns) foreach (var (gt, gs) in gg.Out[x.Id]) o.WriteLine($"{x.Full} -> {gg.Fns[gt].Full}{(gs ? "" : " ?")}"); foreach (var x in gg.Fns) o.WriteLine($"@ {x.Kind} {x.Full} {x.File}:{x.Line} {x.Args}"); } o.WriteLine($"files {gg.Files.Count} functions {gg.Fns.Count(x => x.Kind == "function")} types {gg.Fns.Count(x => x.Kind == "type")} calls {gg.Calls} sure {gg.Out.Sum(x => x.Count(y => y.Item2))} ms {gw.ElapsedMilliseconds}"); return 0; }
                case "--test-phone" when AppPaths.IsTest: { using var pd = System.Text.Json.JsonDocument.Parse(File.ReadAllText(a[1])); foreach (var x in pd.RootElement.EnumerateArray()) o.WriteLine(PhoneChats.Accept(b, x.GetProperty("source").GetString()!, x.GetProperty("text").GetString()!, x.TryGetProperty("roles", out var xr) ? xr.GetString() : null, x.TryGetProperty("kind", out var xk) && xk.GetString() == "share", DateTime.Parse(x.GetProperty("at").GetString()!, System.Globalization.CultureInfo.InvariantCulture)) ? "added" : "known"); return 0; }
                case "--test-phone-show" when AppPaths.IsTest: foreach (var x in b.For(Sections.All).List("c.member='' AND c.updated>=$d AND (c.source LIKE 'Phone %' OR c.source IN ('Gemini','Claude.ai','ChatGPT'))", 1000, ("$d", a.Length > 1 ? a[1] : "")).OrderBy(x => x.Id)) { o.WriteLine($"# {x.Source} | {x.Title}"); foreach (var m in b.For(Sections.All).Messages(x.Id)) o.WriteLine($"{m.Role}: {m.Text.Replace("\n", " / ")}"); } return 0;
                case "--test-usb-code" when AppPaths.IsTest: o.WriteLine(UsbInbox.Code(File.ReadAllBytes(a[1]))); return 0;
                case "--usb-tidy": var ut = PhoneChats.Tidy(b); o.WriteLine($"phone chats {ut.Before} now {ut.After}"); return 0;
                case "--usb-pair": UsbInbox.Pair(a[1],a[2]); o.WriteLine("Paired USB receiver"); return 0;
                case "--usb-pair-phone": UsbInbox.PairPhone(a[1]); o.WriteLine("Confirm pairing on Android"); return 0;
                case "--usb-import": o.WriteLine(UsbInbox.Poll(b)); return 0;
                case "--usb-push": o.WriteLine(UsbInbox.PushChatsToPhone(b)); return 0;
                case "--usb-watch": UsbInbox.Watch(b); return 0;
                case "--usb-pause": UsbInbox.Pause(true); return 0;
                case "--usb-resume": UsbInbox.Pause(false); return 0;
                case "--import": var r = new Importer(b).Run(); if (r == null) { o.WriteLine("busy"); return 2; } o.WriteLine($"files {r.Files} messages {r.NewMessages} keys {r.NewKeys} problems {r.Problems.Count}"); foreach (var p in r.Problems.Take(10)) o.WriteLine("  " + p); return 0;
                case "--chat-folder" when AppPaths.IsTest: try { if (a[1] == "list") { } else if (a[1] == "add") o.WriteLine("added " + ChatPlaces.Add(b, a[2])); else ChatPlaces.Remove(b, a[2]); } catch (ChatPlaces.Problem e) { o.WriteLine("problem " + e.Message); } foreach (var x in ChatPlaces.Rows(b)) o.WriteLine($"{x.Dir} | {x.About}"); return 0;
                case "--sort": using (var c = b.Open()) new ProjectSorter(b).Run(c); o.WriteLine("sorted"); return 0;
                case "--sync": var s = new TeamSync(b).Sync(); o.WriteLine($"sent {s.Sent} received {s.Received} people {string.Join(",", s.People)}{(s.Elsewhere.Count > 0 ? " elsewhere " + string.Join(", ", s.Elsewhere) : "")}"); return 0;
                case "--sync-if-changed": var tw = new TeamSync(b); if (!tw.Changed()) { o.WriteLine("nothing new"); return 0; } var s2 = tw.Sync(); o.WriteLine($"sent {s2.Sent} received {s2.Received} people {string.Join(",", s2.People)}"); return 0;
                case "--export": new Share(b).Export(a[2], "Me", a[1], b.List("c.project=$p AND c.member='' AND c.source NOT IN ('GitHub','LinkedIn')", 100000, ("$p", a[1]))); o.WriteLine("exported"); return 0;
                case "--open": var i = new Share(b).Import(a[1]); o.WriteLine($"{i.From} {i.Project} {i.Chats}"); return 0;
                case "--connect": var app = Connect.Apps().First(x => x.Name == a[1]); Connect.Add(app); o.WriteLine(app.Config); return 0;
                case "--github": var g = new Accounts(b).ReadGitHub(false); o.WriteLine($"repos {g.Repos.Count} private {g.Repos.Count(x => x.Private)} tips {g.Repos.Sum(x => x.Tips().Count)}"); return 0;
                case "--linkedin": var li = new Accounts(b).ReadLinkedIn(a[1]); o.WriteLine($"posts {li.Posts} headline {li.Headline}"); return 0;
                case "--sections": foreach (var (k, v) in Sections.Count(b).OrderByDescending(x => x.Value)) o.WriteLine($"{k} {v}"); return 0;
                case "--team-code" when AppPaths.IsTest: if (a.Length > 1 && a[1] == "new") { o.WriteLine(new TeamSync(b).Renew()); return 0; } if (a.Length > 1) { TeamCode.Save(b.Settings().TeamRepo, TeamCode.Read(string.Join(' ', a.Skip(1))) ?? throw new Exception("not a code")); o.WriteLine("saved"); return 0; } o.WriteLine(new TeamSync(b).Code(b.Settings().TeamRepo)); return 0;
                case "--refine" when AppPaths.IsTest: var rw = System.Diagnostics.Stopwatch.StartNew(); int rmax = a.Length > 2 ? int.Parse(a[2]) : int.MaxValue; var rn = new Refine(b).Run(a[1], _ => { }, () => rw.Elapsed.TotalSeconds < rmax).GetAwaiter().GetResult(); o.WriteLine($"read {rn} left {new Refine(b).Left()} in {rw.Elapsed.TotalSeconds:0} s"); return 0;
                case "--ask" when AppPaths.IsTest: var ak = new Ask(b); var aq = string.Join(' ', a.Skip(2)); var aw = System.Diagnostics.Stopwatch.StartNew(); if (Environment.GetEnvironmentVariable("PEBBLES_PERSONAL") != null) ak = new Ask(b.For(Sections.All)); var ap = a[1].StartsWith("find") ? null : ak.Understand(a[1], aq, new(), default).GetAwaiter().GetResult(); if (ap != null) o.WriteLine($"plan {aw.ElapsedMilliseconds} ms, general {ap.General}: {string.Join(" / ", ap.Things.Select(t => string.Join(",", t)))}"); aw.Restart(); var af = ak.Find(aq, new(), a[1] == "find-light" || LocalAi.Light(a[1]), ap); if (Environment.GetEnvironmentVariable("PEBBLES_TIME") != null) { o.WriteLine($"first time {aw.ElapsedMilliseconds} ms"); aw.Restart(); af = ak.Find(aq, new(), a[1] == "find-light" || LocalAi.Light(a[1]), ap); } o.WriteLine($"found {af.Sources.Count} in {aw.ElapsedMilliseconds} ms"); if (a[1].StartsWith("find")) { o.WriteLine(ak.Prompt(aq, new(), af.Sources, af.Facts, a[1] == "find-light")); return 0; } long first = 0; var aa = ak.Answer(a[1], aq, new(), af.Sources, af.Facts, _ => { if (first == 0) first = aw.ElapsedMilliseconds; }, default).GetAwaiter().GetResult(); o.WriteLine($"first word {first} ms, all {aw.ElapsedMilliseconds} ms\n{aa}"); return 0;
                case "--recall" when AppPaths.IsTest: o.WriteLine(Recall.Run(b, int.Parse(a[1]), a.Length > 2 ? int.Parse(a[2]) : 0)); return 0;
                case "--reply" when AppPaths.IsTest: foreach (var x in a.Skip(1)) o.WriteLine(Holdings.Reply(b, x) ?? "none"); return 0;
                case "--finds" when AppPaths.IsTest: { var fa = new Ask(b.For(Sections.All)); foreach (var line in File.ReadLines(a[2])) { bool fl = a[1] == "find-light"; var ff = fa.Find(line, new(), fl); o.WriteLine("=== " + line + "\n" + fa.Prompt(line, new(), ff.Sources, ff.Facts, fl)); } return 0; }
                case "--holdings" when AppPaths.IsTest: foreach (var x in Holdings.All(b)) o.WriteLine($"{x.App} | {x.Counts} | {x.Dates} | {x.GapText} | {x.How}"); foreach (var x in Holdings.Languages(b)) o.WriteLine($"language | {x.Name} | {x.Projects} | {x.Lines}"); return 0;
                case "--best" when AppPaths.IsTest: o.WriteLine($"{(LocalAi.BestHere == "" ? "none" : LocalAi.BestHere)} light {LocalAi.Light("2b")} {LocalAi.PcText} cuda {LocalAi.CanCuda} {LocalAi.HaveCuda} offered {(LocalAi.CanCuda ? LocalAi.Missing(null) : 0)}"); return 0;
                case "--asks" when AppPaths.IsTest: { var mind = new Ask(Environment.GetEnvironmentVariable("PEBBLES_PERSONAL") != null ? b.For(Sections.All) : b); foreach (var line in File.ReadLines(a[2])) { var aw2 = System.Diagnostics.Stopwatch.StartNew(); if (Holdings.Reply(b, line) is { } hr) { o.WriteLine($"=== {line}\ncounted {aw2.ElapsedMilliseconds} ms\n{hr}"); continue; } var f = mind.Look(a[1], line, new(), default).GetAwaiter().GetResult(); var plan = f.Plan; long p1 = (long)(mind.Fit * 100), p2 = aw2.ElapsedMilliseconds; var said = mind.Answer(a[1], line, new(), f.Sources, f.Facts, _ => { }, default, null, plan?.Self == true).GetAwaiter().GetResult(); o.WriteLine($"=== {line}\nfit {p1}% find {p2} all {aw2.ElapsedMilliseconds} ms, general {plan?.General} self {plan?.Self}: {(plan == null ? "none" : string.Join(" / ", plan.Things.Select(t => string.Join(",", t))))}\n{said}"); foreach (var x in f.Sources.Where(x => said.Contains($"[{x.N}]"))) o.WriteLine($"   [{x.N}] {x.At:d MMM yyyy} {x.Chat.Project}: {Brain.First(x.Text, 150)}"); o.Flush(); } return 0; }
                case "--topics" when AppPaths.IsTest: { var tsw = System.Diagnostics.Stopwatch.StartNew(); int tmax = a.Length > 2 ? int.Parse(a[2]) : int.MaxValue; var tp = new Topics(b); if (a.Length > 1) o.WriteLine($"moved {tp.Run(a[1], (_, _) => { }, () => tsw.Elapsed.TotalSeconds < tmax).GetAwaiter().GetResult()}"); o.WriteLine($"left {tp.Left()} in {tsw.Elapsed.TotalSeconds:0} s"); foreach (var x in b.Projects()) o.WriteLine($"{(Topics.Is(x.Name) ? "topic" : "project")} | {x.Name} | {x.Chats}"); return 0; }
                case "--test-clock" when AppPaths.IsTest: o.WriteLine(Brain.D(Brain.T(a[1]))); return 0;
                case "--test-codemap" when AppPaths.IsTest:
                    var cmRoot = a.Length > 1 ? a[1] : Directory.GetCurrentDirectory();
                    new ProjectScanner(b).Scan(false, cmRoot);
                    o.WriteLine(CodeMap.BenchmarkTokenSavings(b, cmRoot));
                    return 0;
                case "--test-lan" when AppPaths.IsTest:
                    {
                        var k1 = LanSync.DeriveKey("room-alpha-99");
                        var k2 = LanSync.DeriveKey("wrong-room-00");
                        var pkt = LanSync.Encrypt(k1, System.Text.Encoding.UTF8.GetBytes("hello lan"));
                        if (System.Text.Encoding.UTF8.GetString(LanSync.Decrypt(k1, pkt)) != "hello lan") throw new Exception("AES decrypt mismatch");
                        bool rejected = false;
                        try { LanSync.Decrypt(k2, pkt); } catch (System.Security.Cryptography.CryptographicException) { rejected = true; }
                        if (!rejected) throw new Exception("Wrong key was not rejected");

                        var now = Brain.D(DateTime.UtcNow);
                        using (var con = b.Open())
                        {
                            Brain.Exec(con, "INSERT OR REPLACE INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES('c1','Claude','s1','LAN Test','DemoProj',1,'',$u,$u,1,'','',0)", ("$u", now));
                            Brain.Exec(con, "INSERT OR REPLACE INTO msgs(chat,role,ts,text,k) VALUES('c1','user',$u,'my key is sk-proj-1234567890abcdefghijklmnop','m1')", ("$u", now));
                            Brain.Exec(con, "INSERT OR REPLACE INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES('c2','Claude','s2','Private Note','DemoProj',1,'',$u,$u,1,'','',0)", ("$u", now));
                            Brain.Exec(con, "INSERT OR REPLACE INTO msgs(chat,role,ts,text,k) VALUES('c2','user',$u,'secret personal diary','m2')", ("$u", now));
                        }
                        Sections.Set(b, "c2", Sections.Personal);

                        using var l1 = new LanSync(b);
                        using var l2 = new LanSync(b);
                        l1.Start("Alice", "DemoProj", "room-alpha-99");
                        l2.Start("Bob", "DemoProj", "room-alpha-99");
                        var peer = new LanPeer("p1", "Alice", "DemoProj", "127.0.0.1", l1.Port, DateTime.Now, 0);
                        int synced = l2.PullPeerAsync(peer).GetAwaiter().GetResult();
                        var got = b.Messages("lan:Alice:c1");
                        if (synced != 1 || got.Count != 1 || got[0].Text.Contains("sk-proj-1234567890") || b.Get("lan:Alice:c2") != null)
                            throw new Exception($"LAN sync check failed: synced={synced}, got={got.Count}, c2={b.Get("lan:Alice:c2") != null}");
                        o.WriteLine($"lan ok synced={synced} scrubbed={got[0].Text}");
                        return 0;
                    }
                case "--story" when AppPaths.IsTest: if (a.Length > 1) o.WriteLine($"topics {new Story(b).Build(a[1], (_, _, _) => { }, () => true).GetAwaiter().GetResult()}"); foreach (var x in new Story(b).Lines(Sections.All.Where(x => x != Sections.Personal).ToList())) o.WriteLine($"{x.Part} | {x.Project} | {x.Topic} | {x.Day} | {x.Text}"); return 0;
                case "--profile" when AppPaths.IsTest: o.WriteLine(b.Profile(a.Length > 1)); return 0;
                case "--test-update-status" when AppPaths.IsTest:
                    o.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                    {
                        latest = Updates.Newer().GetAwaiter().GetResult(),
                        autoInstall = b.Settings().AutoInstallUpdates,
                        installer = Updates.CanInstall
                    }));
                    return 0;
                case "--update-get" when AppPaths.IsTest: try { o.WriteLine(Updates.Get(a[1], _ => { }).GetAwaiter().GetResult()); } catch (UpdateProblem x) { o.WriteLine("no: " + x.Message); } return 0;
                case "--update-run" when AppPaths.IsTest: Updates.Run(a[1]); return 0;
                case "--backup" when AppPaths.IsTest: o.WriteLine(Path.GetFileName(b.BackupDb())); return 0;
                case "--newer" when AppPaths.IsTest: o.WriteLine(Updates.Newer().GetAwaiter().GetResult() ?? "none"); return 0;
                case "--get-llm" when AppPaths.IsTest: Services.LocalAi.Download(Services.LocalAi.Models.FirstOrDefault(m => m.Id == a[1]), _ => { }, default, a[1] == "nvidia").GetAwaiter().GetResult(); o.WriteLine("ready"); return 0;
                case "--test-live" when AppPaths.IsTest: using (new Live(() => { var lr = new Importer(b).Run(); if (lr?.NewMessages > 0) o.WriteLine($"new {lr.NewMessages}"); })) { o.WriteLine("watching"); Thread.Sleep(int.Parse(a[1]) * 1000); } return 0;
#if CROSS
                case "--read-now": File.WriteAllText(Cross.Shortcut.Word, "read"); return 0; // for the shortcut list of a Linux desktop
                case "--test-vault" when AppPaths.IsTest:
                    { o.WriteLine($"open {VaultPassword.Use(a[1])}"); var v = new VaultService(); if (a.Length > 2 && VaultPassword.Now != null) v.Add(a[2], a[3]); o.WriteLine("keys " + string.Join(",", v.All().Select(s => s.Label))); VaultPassword.Forget(); o.WriteLine("locked " + v.All().Count); return 0; }
#endif
                case "--test-access" when AppPaths.IsTest: Access.Set(a[1], a.Skip(2)); o.WriteLine(string.Join(",", Access.Of(a[1]))); return 0;
                case "--test-contacts" when AppPaths.IsTest: Access.SetContacts(a[1], a[2] == "1"); o.WriteLine(Access.ContactsAllowed(a[1]) ? "contacts=1" : "contacts=0"); return 0;
                case "--test-section" when AppPaths.IsTest: Sections.Set(b, a[1], a[2]); o.WriteLine(Sections.Mostly(b, a[1])); return 0;
                case "--test-browser" when AppPaths.IsTest: Browser.Register(); o.WriteLine(Browser.Folder); return 0;
                case "--brief" when AppPaths.IsTest: o.WriteLine(Brief.Of(b.Messages(a[1])) ?? "none"); return 0;
                case "--setup": o.WriteLine(Connect.Manual()); return 0;
                case "--web": var w = new Importer(b).ReadWeb(a[1]); o.WriteLine($"{w.Source} chats {w.Chats} messages {w.NewMessages} keys {w.NewKeys}"); return 0;
                case "--exports": foreach (var x in new Importer(b).ExportFiles()) o.WriteLine($"{x.Name} slim {x.CanSlim}: {x.Line}"); return 0;
                case "--slim": o.WriteLine(new Importer(b).Slim(a[1])); return 0;
                case "--bin": new Importer(b).Bin(a[1]); o.WriteLine("moved"); return 0;
                case "--teams" when AppPaths.IsTest: if (a.Length > 2 && a[1] == "leave") Teams.Leave(b, a[2]); else if (a.Length > 1) Teams.Open(b, a[1] == "new" ? "" : a[1]); foreach (var t in Teams.All(b.Settings())) o.WriteLine($"{(Teams.Same(t.Repo, b.Settings().TeamRepo) ? "open" : "other")} {t.Project} {t.Repo}"); return 0;
                case "--sync-team" when AppPaths.IsTest: var st = new TeamSync(b, a[1]).Sync(); o.WriteLine($"sent {st.Sent} received {st.Received} people {string.Join(",", st.People)}"); return 0;
                case "--test-place" when Accounts.Testing: Teams.Open(b, ""); var pl = new Accounts(b).Place(a[1], ""); Teams.Change(b, null, t => { t.Repo = pl.Url; t.Project = a[1]; }); o.WriteLine($"{pl.Full} private {pl.Private}"); return 0;
                case "--test-delete" when Accounts.Testing: o.WriteLine("deleted " + new Accounts(b).DeletePlace(a[1])); return 0;
                case "--test-relay" when AppPaths.IsTest:
                    using (var lt = new LiveTeams(b))
                    {
                        lt.Got += (_, by, n) => { lock (o) o.WriteLine($"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} got {n} from {by}"); }; lt.Changed += () => { lock (o) o.WriteLine($"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {(lt.Ready(b.Settings().TeamRepo) ? "live" : "not live")} with {lt.Of(b.Settings().TeamRepo)?.Here.Length ?? 0}"); };
                        var end = DateTime.Now.AddSeconds(int.Parse(a[1])); lt.Refresh(); long seen = 0; string? line; using var input = new StreamReader(Console.OpenStandardInput()); var read = input.ReadLineAsync();
                        while (DateTime.Now < end) { if (read.Wait(200)) { line = read.Result; if (line == null) read = Task.Delay(-1).ContinueWith(_ => (string?)null); else { if (line.StartsWith("say ")) Teams.Write(b, b.Settings().TeamRepo, line[4..]); lt.Push(); seen++; if (line == "end") break; read = input.ReadLineAsync(); } } }
                        o.WriteLine("done " + seen);
                    }
                    return 0;
                case "--test-code" when AppPaths.IsTest:
                    var cx = new CodePush(b, a[1]);
                    try
                    {
                        switch (a[2])
                        {
                            case "see": var cs = cx.See(true); o.WriteLine($"repo {cs.Repo} branch {cs.Branch} changed {string.Join(",", cs.Changed)} ahead {cs.Ahead} behind {cs.Behind} stuck {cs.Stuck} waste {string.Join(",", cx.Waste())}"); foreach (var k in cs.Kept) o.WriteLine(k.Line); break;
                            case "begin": cx.Begin(a[3]); o.WriteLine("ready"); break; case "save": o.WriteLine(cx.Save(a.Length > 3 ? a[3] : "")); break; case "get": o.WriteLine(cx.Get()); break; case "go": cx.Go(a[3]); o.WriteLine("ok"); break; case "log": o.WriteLine(string.Join("\n", cx.Log(20))); break;
                            case "fine": cx.Fine(cx.See().Kept); break; case "drop": cx.Drop(cx.Waste()); break; case "turn": o.WriteLine(cx.Turn(int.Parse(a[3]), int.Parse(a[4])) ?? "nothing"); break; case "site": o.WriteLine(cx.Site); break;
                        }
                    }
                    catch (Exception x) when (x is CodePush.Problem or TeamSync.Problem or Accounts.Problem) { o.WriteLine("no: " + x.Message); }
                    return 0;
                case "--test-cloud" when AppPaths.IsTest && a.Length > 1: o.WriteLine(new Cloud(b, t => o.WriteLine(t)).Rehearse().GetAwaiter().GetResult()); return 0;
                case "--test-cloud" when AppPaths.IsTest: try { o.WriteLine("ready in " + new Cloud(b, t => o.WriteLine(t)).Connect(default).GetAwaiter().GetResult()); } catch (Cloud.Problem x) { o.WriteLine($"no: {x.Message} {x.Page}"); } return 0;
                case "--test-changed" when AppPaths.IsTest: o.WriteLine(new TeamSync(b).Changed(a.Length > 1)); return 0;
                case "--test-receive" when AppPaths.IsTest: var rc = new TeamSync(b).Sync(true); o.WriteLine($"sent {rc.Sent} received {rc.Received}"); return 0;
                case "--team-start" when Accounts.Testing: var su = Teams.Start(b, a[1], a[2], a[3], hub: a.Length > 4 && a[4] == "hub"); var sr = new TeamSync(b, su).Sync(); o.WriteLine($"{su} sent {sr.Sent}"); return 0;
                case "--team-letter" when Accounts.Testing: o.WriteLine(Teams.Letter(b, b.Settings().TeamRepo)); return 0;
                case "--team-paste" when Accounts.Testing: var pu = Teams.JoinWith(b, a[1]); var pr = new TeamSync(b, pu).Sync(true); o.WriteLine($"received {pr.Received} project {b.Settings().TeamProject} as {b.Settings().TeamAs}"); return 0;
                case "--team-share" when AppPaths.IsTest: Teams.ShareProject(b, b.Settings().TeamRepo, a[1]); return 0;
                case "--team-send" when AppPaths.IsTest: foreach (var x in a.Skip(1)) Teams.Send(b, b.Settings().TeamRepo, x); return 0;
                case "--team-say" when AppPaths.IsTest: Teams.Write(b, b.Settings().TeamRepo, a[1]); return 0;
                case "--team-talk" when AppPaths.IsTest: foreach (var m in Teams.Talk(b, b.Settings().TeamRepo)) o.WriteLine($"{(m.Who == "" ? "me" : m.Who)}: {m.Text}"); return 0;
                case "--team-like" when AppPaths.IsTest: o.WriteLine(Teams.Like(b, a[1]) is { } lk ? $"{lk.Name} {lk.Chats}" : "none"); return 0;
                case "--team-repair" when AppPaths.IsTest: Teams.Repair(b); foreach (var t in Teams.All(b.Settings())) o.WriteLine($"{t.Project} {t.Repo}"); return 0;
                case "--waiting" when Accounts.Testing: o.WriteLine("waiting " + string.Join(",", new Accounts(b).Waiting(b.Settings().TeamRepo))); return 0;
                case "--downloads": foreach (var x in new Importer(b).FromDownloads(a.Length > 1)) o.WriteLine($"{x.Source} chats {x.Chats} messages {x.NewMessages}"); o.WriteLine("done"); return 0;
                case "--find":
                case "--find-json":
                {
                    var fw = System.Diagnostics.Stopwatch.StartNew();
                    bool jsonOut = a[0] == "--find-json";
                    bool robotMeta = a.Contains("--robot-meta");
                    string month = "";
                    var qTerms = new List<string>();
                    for (int idx = 1; idx < a.Length; idx++)
                    {
                        if (a[idx] == "--month" && idx + 1 < a.Length) { month = a[++idx].Trim(); }
                        else if (a[idx] == "--robot-meta") { robotMeta = true; }
                        else qTerms.Add(a[idx]);
                    }
                    var qStr = string.Join(' ', qTerms);
                    var fr = b.Search(qStr, month != "" ? 60 : 12, "", out var also);
                    if (month != "") fr = fr.Where(x => x.Updated.ToString("yyyy-MM").StartsWith(month, StringComparison.OrdinalIgnoreCase)).Take(10).ToList();
                    else fr = fr.Take(10).ToList();
                    if (jsonOut)
                    {
                        var hits = fr.Select(x => new { id = x.Id, source = x.From, project = x.Project, date = x.Updated.ToString("yyyy-MM-dd"), title = Scrubber.Clean(x.Title), snippet = Scrubber.Clean(x.Snippet) }).ToList();
                        var payloadJson = System.Text.Json.JsonSerializer.Serialize(hits);
                        if (robotMeta)
                        {
                            long retTok = Math.Max(1, payloadJson.Length / 4);
                            long rawTok = Math.Max(retTok, fr.Sum(x => Math.Max(200, x.Count * 110)));
                            double savedPct = Math.Clamp((1.0 - (double)retTok / rawTok) * 100.0, 0.0, 99.9);
                            var metaEnv = new { schema_version = 1, elapsed_ms = fw.ElapsedMilliseconds, timed_out = false, month = month == "" ? null : month, estimated_tokens_returned = retTok, estimated_tokens_saved_pct = Math.Round(savedPct, 2), count = hits.Count, hits };
                            o.WriteLine(System.Text.Json.JsonSerializer.Serialize(metaEnv));
                        }
                        else o.WriteLine(payloadJson);
                        return 0;
                    }
                    if (Environment.GetEnvironmentVariable("PEBBLES_TIME") != null) o.WriteLine($"{fw.ElapsedMilliseconds} ms, also {string.Join(", ", also)}");
                    foreach (var x in fr) o.WriteLine($"{x.Source} | {x.Project} | {x.Title} | {x.Snippet}");
                    return 0;
                }
                case "--hook-pretool":
                {
                    var cwd = a.Length > 1 ? a[1] : Directory.GetCurrentDirectory();
                    var cp = CodeMap.ResolveProject(b, cwd);
                    var proj = cp?.Name ?? Path.GetFileName(cwd.TrimEnd('\\', '/'));
                    var cg = CodeGuard.CheckBeforeWork(b, cwd);
                    var facts = KnowledgeGraph.QueryFacts(b, proj, "", "", 2);
                    var sbHook = new StringBuilder();
                    sbHook.Append($"[Pebbles] {proj}: {cg.FirstLine}");
                    if (facts.Count > 0) sbHook.Append(" | Facts: " + string.Join("; ", facts.Select(f => Brain.First(Scrubber.Clean(f.FactText), 65))));
                    o.WriteLine(Brain.First(sbHook.ToString(), 340));
                    return 0;
                }
                case "--commits": foreach (var x in new CodeLinks(b).Of(b.Get(a[1])!)) o.WriteLine(x.Line); return 0;
                case "--commit": var (cm, cf) = new CodeLinks(b).For(a[1]); o.WriteLine(cm?.Line ?? "not found"); foreach (var x in cf) o.WriteLine($"{x.Id} {x.Title}"); return 0;
                case "--handoff": o.WriteLine(new CodeLinks(b).Handoff(b.Get(a[1])!)); return 0;
                case "--summarize": o.WriteLine(new Ai(b).Summarize(b.Get(a[1])!).GetAwaiter().GetResult()); return 0;
                case "--about": var ab = new Ai.About(int.Parse(a[1]), a.ElementAtOrDefault(2) ?? Ai.Styles[0], a.ElementAtOrDefault(3) ?? Ai.Uses[0], a.ElementAtOrDefault(4) ?? "English", a.ElementAtOrDefault(5) is { } ex && ex != "--request" ? ex : ""); if (a.Contains("--request")) { o.WriteLine(new Ai(b).AboutRequest(ab)); return 0; } var at = new Ai(b).WriteAbout(ab).GetAwaiter().GetResult(); o.WriteLine($"[{Ai.Count(at)} words]\n{at}"); return 0;
                case "--get-model": Meaning.Download(_ => { }).GetAwaiter().GetResult(); o.WriteLine("ready"); return 0;
                case "--learn": using (var mm = new Meaning(1)) { var lw = System.Diagnostics.Stopwatch.StartNew(); int max = a.Length > 1 ? int.Parse(a[1]) : int.MaxValue; o.WriteLine($"left {mm.Learn(b, _ => lw.ElapsedMilliseconds < max * 1000L, a.Length > 2 ? int.Parse(a[2]) : Meaning.Workers)} in {lw.ElapsedMilliseconds} ms"); } return 0;
                case "--near": using (var mm = new Meaning()) foreach (var q in a.Skip(1)) { o.WriteLine("== " + q); foreach (var x in mm.Nearest(b, q, 5)) o.WriteLine($"{x.How:0.000} {Brain.First(b.Get(x.Chat)?.Title ?? "", 80)}"); } return 0;
                case "--review": o.WriteLine(new Accounts(b).Review()); return 0;
                // changing a GitHub account needs a click in the window; from here only the test server can be changed
                case "--test-create" when Accounts.Testing: var nr = new Accounts(b).Create(a[1], "", true, a.Length > 2 ? a[2] : ""); o.WriteLine($"{nr.Repo.Full} private {nr.Repo.Private} {nr.Note}"); return 0;
                case "--test-invite" when Accounts.Testing: var iv = new Accounts(b).Invite(a[1], a[2], ""); var ts = b.Settings(); ts.TeamRepo = iv.Url; ts.TeamProject = a[1]; b.SaveSettings(ts); o.WriteLine($"{iv.Url} {iv.Note}"); return 0;
                case "--test-join" when Accounts.Testing: var ac = new Accounts(b); ac.Use(null); var of = ac.Offers(); foreach (var x in of) o.WriteLine($"offer {x.Id} {x.Full} from {x.From}"); if (of.Count == 0) return 0; ac.Join(of[0]); var jr = new TeamSync(b).Sync(true); o.WriteLine($"sent {jr.Sent} received {jr.Received} people {string.Join(",", jr.People)} project {b.Settings().TeamProject} as {b.Settings().TeamAs}"); return 0;
                case "--accounts": o.WriteLine(string.Join("\n", Accounts.Known())); return 0;
                case "--git": o.WriteLine(Git.Exe); return TeamSync.HasGit() ? 0 : 1;
                case "--scan-projects": var ps = new ProjectScanner(b).Scan(false, a.Length > 1 ? a[1] : null); o.WriteLine($"projects {ps.Projects} files {ps.FilesScanned} symbols {ps.SymbolsIndexed} in {ps.ElapsedMs} ms{(ps.SkippedOnBattery ? " (skipped on battery)" : "")}"); foreach (var cp in ProjectScanner.ListProjects(b)) o.WriteLine($"  {cp.Name} ({cp.Kind}{(cp.Branch != "" ? ", " + cp.Branch : "")}) | {cp.Files} files, {cp.Symbols} syms, {cp.ChatCount} chats | {cp.Root}"); return 0;
                case "--repomap": o.WriteLine(CodeMap.BuildRepoMap(b, a.Length > 1 ? a[1] : "", a.Length > 2 ? string.Join(' ', a.Skip(2)) : "")); return 0;
                case "--symbol": o.WriteLine(CodeMap.FindSymbol(b, a[1], a.Length > 2 ? a[2] : "")); return 0;
                case "--code-search": o.WriteLine(CodeMap.SearchCode(b, a[1], a.Length > 2 ? a[2] : "")); return 0;
                case "--slice": o.WriteLine(CodeMap.ReadCodeSlice(b, a[1], a.Length > 2 ? int.Parse(a[2]) : 1, a.Length > 3 ? int.Parse(a[3]) : 80)); return 0;
                case "--project-report": o.WriteLine(ProjectDossier.Build(b, a.Length > 1 ? string.Join(' ', a.Skip(1)) : "Pebbles")); return 0;
                case "--check-before-work": var cbw = CodeGuard.CheckBeforeWork(b, a.Length > 1 ? a[1] : Directory.GetCurrentDirectory()); o.WriteLine(cbw.Summary); return cbw.Stop ? 2 : 0;
                case "--hierarchy": o.WriteLine(ProjectHierarchy.ListHierarchyText(b)); return 0;
                case "--merge-projects": o.WriteLine(ProjectHierarchy.MergeProjects(b, a[1], a.Skip(2))); return 0;
                case "--split-project": o.WriteLine(ProjectHierarchy.SplitProject(b, a[1], a.Skip(2))); return 0;
                case "--export-bundle":
                    var eb = BundleSync.ExportProjectBundle(b, a[1], a.Length > 4 ? a[4] : null, a.Length > 3 ? a[3] : "ledger", a[2], a.Length > 5 ? a[5] : null);
                    o.WriteLine($"exported {eb.BundleId} facts={eb.FactCount} footprints={eb.FootprintCount} threads={eb.ThreadCount} encrypted={eb.Encrypted}");
                    return 0;
                case "--import-bundle":
                    var ib = BundleSync.ImportProjectBundle(b, a[1], a.Length > 2 ? a[2] : "merge", a.Length > 3 ? a[3] : null, a.Length > 4 ? a[4] : "teammate");
                    o.WriteLine($"imported {ib.BundleId} facts={ib.FactsImported} footprints={ib.FootprintsImported} threads={ib.ThreadsImported}");
                    return 0;
                case "--artifact":
                    var ar = ArtifactEngine.GenerateArtifact(b, a[1], a.Length > 2 && a[2] != "-" ? a[2] : null, a.Length > 3 && a[3] != "-" ? a[3] : null, a.Length > 4 && a[4] != "-" ? a[4] : null);
                    o.WriteLine($"artifact {ar.Type} pages={ar.PdfPages} warnings={ar.ValidationWarnings.Count}\n{ar.Markdown}");
                    return 0;
                case "--test-ask-write" when AppPaths.IsTest:
                    var akw = new Ask(b);
                    var prev = a.Length > 2 ? new List<Ask.Turn> { new(a[2], a.Length > 3 ? a[3] : "# Resume\n## Summary\nBuilt projects.") } : new List<Ask.Turn>();
                    var wi = akw.ClassifyWrite(a[1], prev);
                    if (wi == null) { o.WriteLine("QUESTION"); return 0; }
                    var (wtxt, wmiss) = akw.Write("", a[1], wi, prev, _ => { }, default).GetAwaiter().GetResult();
                    o.WriteLine($"WRITE {wi.Kind} detail={wi.Detail} lang={wi.Language} followup={wi.IsFollowUp}\n{(wmiss != null ? "MISSING: " + wmiss + "\n" : "")}{wtxt}");
                    return 0;
                case "--test-pdf" when AppPaths.IsTest:
                    int pg = PdfWriter.FromMarkdown(File.ReadAllText(a[1]), a[2]);
                    o.WriteLine($"pdf pages={pg} bytes={new FileInfo(a[2]).Length}");
                    return 0;
                case "--test-journey" when AppPaths.IsTest:
                    var jrep = JourneyService.Compute(b, a[1], force: true);
                    o.WriteLine(System.Text.Json.JsonSerializer.Serialize(jrep));
                    return 0;
                case "--test-vault" when AppPaths.IsTest:
                    switch (a[1])
                    {
                        case "add-files":
                            var (vak, vaf, unp) = b.Vault.AddFiles(a.Skip(2));
                            o.WriteLine($"keys={vak} files={vaf} unprot={unp.Count}");
                            return 0;
                        case "find":
                            foreach (var vf in VaultService.FindKeyFiles(a[2])) o.WriteLine(vf);
                            return 0;
                        case "list":
                            foreach (var vs in b.Vault.All()) o.WriteLine($"{vs.Service}|{vs.IsFile}|{vs.Label}|{vs.Places.Count}|{vs.FileName}");
                            return 0;
                        case "bench500":
                            var batch = Enumerable.Range(0, 500).Select(i => new Models.VaultSecret { Label = $"KEY_{i}", Value = $"gsk_madeupkey_{i:D4}_abcdefghij", Source = "bench" }).ToList();
                            b.Vault.AddFound(batch);
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            var all500 = b.Vault.All();
                            var filtered = all500.Where(s => s.Service == "Groq" && s.Label.Contains("42")).ToList();
                            sw.Stop();
                            o.WriteLine($"all={all500.Count} filtered={filtered.Count} ms={sw.ElapsedMilliseconds}");
                            return 0;
                        case "format":
                            var sel = b.Vault.All().Where(s => !s.IsFile).Take(4);
                            o.WriteLine(VaultService.FormatSelected(sel, a[2]));
                            return 0;
                    }
                    return 1;
                case "--test-hide" when Accounts.Testing: new Accounts(b).MakePrivate(a[1]); o.WriteLine("private"); return 0;
                default: o.WriteLine("Unknown option"); return 1;
            }
        }
        catch (Exception e) { o.WriteLine("ERROR " + e.Message); return 1; }
    }
}
