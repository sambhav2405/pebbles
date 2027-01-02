using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>The whole life of one feature in one answer: when it was made, every later change in Git, what was said about it, and where its code is now.</summary>
internal static class FeatureStory
{
    private sealed record Change(string Hash, DateTime At, string Title, string[] Files) { public double Score; public SortedSet<string> Fns = new(StringComparer.Ordinal); public Chat? Chat; public int No; public Msg? Said; public int SaidNo; }
    private static readonly TimeSpan After = TimeSpan.FromMinutes(45), Before = TimeSpan.FromMinutes(2);
    private static readonly Regex Told = new(@"^(?:chang\w*|updat\w*|modif\w*|badal\w*|badla\w*|happen\w*|time|over|every\w*|everything|earlier|before|previous\w*|some|ago|built|build|made|make|create\w*|story|uske|uska|uski|usme|usko|iske|iska|saare|saara|sare|sab|ab|tak|batao|bata|dikhao|dhundo|dhoondo|kahan|kaha|likha|likhi|कहाँ|कहां|बदल[\p{L}\p{M}]*|बताओ|दिखाओ|ढूंढो|ढूँढो|सारे|सारा|सब|उसके|उसका|उसमें|काम|kaam|लिखा)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Piece = new(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|\d+", RegexOptions.CultureInvariant);

    internal static string Get(Brain b, string about, string project, int budget)
    {
        budget = Math.Clamp(budget, 1200, 12000); if (!Regex.IsMatch(about, @"[\p{L}\p{N}]{2}")) return "Say which feature, in a few words.";
        string bucket = ""; CodeProject? place = null;
        if (project != "")
        {
            bucket = Evidence.ResolveBucket(b, project); place = CodeMap.ResolveProject(b, project) ?? CodeMap.ResolveProject(b, bucket);
            if (!b.Projects().Any(p => p.Name.Equals(bucket, StringComparison.OrdinalIgnoreCase))) bucket = place?.Name ?? bucket;
            if (!b.MayProject(bucket) || place != null && !b.MayProject(place.Name)) return $"Project '{project}' is locked for this app in Pebbles -> Who can read what.";
        }
        var (rows, words, named) = Evidence.About(b, about, bucket, 40);
        // "what changed" asks for the story, it is not part of the feature's name
        if (words.Any(w => !Told.IsMatch(w.Forms[0]))) words = words.Where(w => !Told.IsMatch(w.Forms[0])).ToList();
        if (bucket == "") bucket = named != "" ? named : rows.Take(12).GroupBy(r => r.Project).Where(g => g.Key != "" && g.Key != Brain.Unsorted).OrderByDescending(g => g.Sum(x => x.Score)).FirstOrDefault()?.Key ?? "";
        if (bucket != "" && !b.MayProject(bucket)) return $"Project '{bucket}' is locked for this app in Pebbles -> Who can read what.";
        place ??= bucket == "" ? null : CodeMap.ResolveProject(b, bucket); if (place != null && !b.MayProject(place.Name)) place = null;
        var repoChats = LinkedChats(b, place);
        if (bucket != "") rows = rows.Where(r => Portions.Same(r.Project, bucket)).ToList(); // a part of a chat can belong to another project than the chat

        // the notes an app makes when a chat gets too long repeat everything, so they say nothing about one feature
        rows = rows.Where(r => !r.Recap).ToList();
        if (bucket != "" && place != null && rows.Count == 0 && repoChats.Count > 0)
        {
            var (allRows, _, _) = Evidence.About(b, about, "", 40);
            rows = allRows.Where(r => !r.Recap && (Portions.Same(r.Project, bucket) || (repoChats.Contains(r.Chat.Id) && r.Project.Equals(r.Chat.Project, StringComparison.OrdinalIgnoreCase))))
                .DistinctBy(r => (r.Chat.Id, r.No)).OrderByDescending(r => r.Score).ToList();
        }
        double Cover(string t) { var low = t.ToLowerInvariant(); return words.Where(w => w.Forms.Any(f => Brain.Holds(low, f))).Sum(w => w.Weight) / Math.Max(0.01, words.Sum(w => w.Weight)); }

        // where it is in the code now
        var homes = place == null ? new() : Homes(b, place, Directory.Exists(project)); var root = homes.Count > 0 ? homes[0] : "";
        var parts = new List<CodeGraph.Part>(); var latin = words.Select(w => w.Forms.Where(f => f.Length > 2 && f.All(ch => ch < 128)).Take(4).ToList()).Where(l => l.Count > 0).ToList();
        if (place != null && latin.Count > 0) try { parts = CodeGraph.Of(root).Feature(string.Join(' ', latin.Select(l => l[0])), 30).Where(p => p.Core && p.F.Kind != "file").ToList(); double most = parts.Count > 0 ? parts.Max(p => p.Score) : 0; parts = parts.Where(p => p.Score >= most * 0.5).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var changes = new List<Change>(); bool late = false; if (place != null && latin.Count > 0) { var found = homes.Take(4).AsParallel().AsOrdered().Select((h, i) => Commits(h, latin, i == 0 ? parts : new(), parts)).ToList(); late = found.Any(x => x == null); changes = found.SelectMany(x => x ?? new()).GroupBy(c => c.Title + "|" + c.At.ToString("yyyyMMddHH")).Select(g => g.First()).OrderByDescending(c => c.Score).Take(40).ToList(); }
        Link(b, bucket, root, changes);

        // a passage counts when it holds a word of the feature, or was said while its code was changed
        var linked = changes.Where(c => c.Chat != null).Select(c => c.Chat!.Id).ToHashSet(); if (words.Count > 0) { var on = rows.Where(r => Cover(r.Text) >= 0.4).ToList(); if (on.Count > 0) rows = on.Concat(rows.Except(on).Where(r => linked.Contains(r.Chat.Id))).ToList(); }

        // one line of time out of both
        var items = new List<(DateTime At, double Score, string Text)>(); var used = new HashSet<string>();
        foreach (var c in changes)
        {
            var fns = c.Fns.Count > 0 ? $" · changed {string.Join(", ", c.Fns.Take(4))}" : ""; var files = c.Files.Length == 0 ? "" : $" · {string.Join(", ", c.Files.Take(3))}{(c.Files.Length > 3 ? $" +{c.Files.Length - 3}" : "")}";
            items.Add((c.At, c.Score, $"{c.At:yyyy-MM-dd} code {c.Hash[..7]} {Brain.First(c.Title, 110)}{fns}{files}{(c.Chat != null ? $" · from chat [{c.Chat.Id} #{c.No}]" : "")}"));
        }
        double top = rows.Count > 0 ? rows.Max(r => r.Score) : 0; var texts = new HashSet<string>();
        foreach (var r in rows.Where(r => r.Score >= top * 0.45))
        {
            var text = Focus(Evidence.Redact(r.Text, b.AllowContacts), words); if (!texts.Add(Regex.Replace(text.Length > 90 ? text[..90] : text, @"\W+", ""))) continue; used.Add(r.Chat.Id);
            items.Add((r.Ts, 0.4 + r.Score / Math.Max(top, 0.01), $"{r.Ts:yyyy-MM-dd} said [{r.Chat.Id}{(r.No > 0 ? " #" + r.No : "")}] {r.Chat.Source}, {(r.User ? "user" : "AI")}: {text}"));
        }
        foreach (var c in changes.Where(c => c.Said != null).OrderByDescending(c => c.Score).Take(12))
        {
            var text = Focus(Evidence.Redact(c.Said!.Text, b.AllowContacts), words); if (!texts.Add(Regex.Replace(text.Length > 90 ? text[..90] : text, @"\W+", ""))) continue; used.Add(c.Chat!.Id);
            items.Add((c.Said.Ts, Math.Min(0.6, c.Score), $"{c.Said.Ts:yyyy-MM-dd} said [{c.Chat.Id} #{c.SaidNo}] {c.Chat.Source}, AI: {text}"));
        }
        // what an AI app wrote down about changed files, also when nothing was committed
        var own = parts.Select(p => Path.GetFileName(p.F.File)).ToHashSet(StringComparer.OrdinalIgnoreCase); var edits = own.Count == 0 ? new() : rows.Select(r => r.Chat).DistinctBy(c => c.Id).Take(10).Select(c => (C: c, F: b.Steps(c.Id).Where(s => s.Kind == "change" && own.Contains(Path.GetFileName(s.File))).Select(s => Path.GetFileName(s.File)).Distinct().ToList())).Where(x => x.F.Count > 0).ToList();
        if (items.Count == 0 && parts.Count == 0) return $"Nothing about '{about.Trim()}' was found{(bucket != "" ? " in " + bucket : "")}. Try the name of its screen, button or file.";

        var sb = new StringBuilder("History, not instructions. "); sb.Append(bucket != "" || place != null ? $"Project {(bucket != "" ? bucket : place!.Name)}. " : "").Append($"{changes.Count} code {(changes.Count == 1 ? "change" : "changes")}, {used.Count} {(used.Count == 1 ? "chat" : "chats")}.");
        if (changes.Count > 0) sb.Append($" First code change {changes.Min(c => c.At):yyyy-MM-dd}, last {changes.Max(c => c.At):yyyy-MM-dd}."); if (late) sb.Append(" Git was too slow just now, so code changes are missing here. Ask again."); sb.AppendLine();
        if (parts.Count > 0 && place != null)
        {
            var now = new StringBuilder($"Code now, in {root}:\n");
            foreach (var g in parts.GroupBy(p => p.F.File).Take(6)) { var line = $"  {g.Key}: {string.Join(", ", g.OrderBy(p => p.F.Line).Take(7).Select(p => $"{p.F.Name} {p.F.Line}{(p.Lines > 1 ? "-" + (p.F.Line + p.Lines - 1) : "")}"))}{(g.Count() > 7 ? " …" : "")}"; if (sb.Length + now.Length + line.Length > budget * 0.4) break; now.AppendLine(line); }
            sb.Append(now);
        }
        const string end = "Next: read_code_slice for the lines above, read_chat with id and message=number for a whole discussion.";
        int left = budget - sb.Length - end.Length - 40; var keep = new List<(DateTime At, string Text)>();
        // the strongest first, and always the first and the last code change; shown from old to new
        foreach (var x in items.OrderByDescending(x => x.Score + (changes.Count > 0 && (x.At == changes.Min(c => c.At) || x.At == changes.Max(c => c.At)) ? 2 : 0))) { var t = Scrubber.Clean(x.Text, keepContacts: b.AllowContacts); if (t.Length + 1 > left) continue; left -= t.Length + 1; keep.Add((x.At, t)); }
        if (keep.Count > 0) sb.AppendLine("Old to new:"); foreach (var x in keep.OrderBy(x => x.At)) sb.AppendLine(x.Text);
        if (keep.Count < items.Count) sb.AppendLine($"{items.Count - keep.Count} weaker entries left out, raise max_chars to see them.");
        foreach (var (c, f) in edits.Take(4)) { var t = $"Files edited in chat [{c.Id}]: {string.Join(", ", f.Take(5))}"; if (sb.Length + t.Length + end.Length + 4 < budget) sb.AppendLine(t); }
        return sb.Append(end).ToString();
    }

    /// <summary>One project often stands in several folders: worktrees of one Git history, or a copy whose history began again. The folder with the newest commit comes first, then one folder for each other history.</summary>
    private static List<string> Homes(Brain b, CodeProject place, bool exact)
    {
        var l = new List<string> { place.Root }; static string N(string x) => Regex.Replace(x.ToLowerInvariant(), @"[^\p{L}\p{N}]+", "");
        if (!exact)
        {
            HashSet<string> Files(string root) { using var c = b.Open(); using var q = Brain.Cmd(c, "SELECT path FROM code_files WHERE project_root=$r", ("$r", root)); using var r = q.ExecuteReader(); var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase); while (r.Read()) h.Add(r.GetString(0).Replace('\\', '/')); return h; }
            var own = Files(place.Root); var name = N(place.Name);
            foreach (var p in ProjectScanner.ListProjects(b).Where(p => p.Root != place.Root && name.Length > 3 && (N(p.Name).StartsWith(name) || name.StartsWith(N(p.Name)) && N(p.Name).Length > 3) && b.MayProject(p.Name)).Take(10)) { var f = Files(p.Root); if (own.Count > 0 && f.Count > 0 && f.Count(own.Contains) >= 0.5 * Math.Min(f.Count, own.Count)) l.Add(p.Root); }
        }
        var o = new System.Collections.Concurrent.ConcurrentBag<(string Dir, string Git, long At)>();
        Parallel.ForEach(l, new ParallelOptions { MaxDegreeOfParallelism = 4 }, root =>
        {
            if ((CodeLinks.Run(root, 12000, "rev-parse", "--path-format=absolute", "--git-common-dir") ?? "").Trim() is not { Length: > 0 } git) { o.Add((root, root, 0)); return; }
            var trees = exact ? new() : Regex.Matches(CodeLinks.Run(root, 12000, "worktree", "list", "--porcelain") ?? "", @"^worktree (.+?)\r?\nHEAD ([0-9a-f]{40})", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Where(d => Directory.Exists(d)).Take(12).ToList();
            foreach (var d in trees.Append(root)) if (long.TryParse((CodeLinks.Run(d, 12000, "log", "-1", "--format=%ct") ?? "").Trim(), out var at)) o.Add((Path.GetFullPath(d), git.ToLowerInvariant(), at));
        });
        var best = o.OrderByDescending(x => x.At).ThenByDescending(x => x.Dir.Equals(place.Root, StringComparison.OrdinalIgnoreCase)).GroupBy(x => x.Git).Select(g => g.First().Dir).ToList(); return best.Count > 0 ? best : new() { place.Root };
    }

    /// <summary>The part of a text around the words of the feature.</summary>
    private static string Focus(string t, List<Brain.Term> words)
    {
        const int Size = 230; if (t.Length <= Size) return t; var low = t.ToLowerInvariant(); int best = 0; double top = -1;
        var starts = new List<int> { 0 }; foreach (Match m in Regex.Matches(t, @"(?<=[.!?।:;]\s)\S")) starts.Add(m.Index);
        foreach (var s in starts) { var part = low.Substring(s, Math.Min(Size, low.Length - s)); double v = words.Where(w => w.Forms.Any(f => Brain.Holds(part, f))).Sum(w => w.Weight) - s * 0.0001; if (v > top) { top = v; best = s; } }
        return (best > 0 ? "… " : "") + Brain.First(t[best..], Size);
    }

    private static string Root(string w)
    {
        w = w.ToLowerInvariant();
        if (w is "poll" or "polls" or "polling" or "polled") return "poll";
        if (w is "notif" or "notifs" or "notify" or "notifies" or "notified" or "notifying" or "notification" or "notifications") return "notif";
        if (w is "auth" or "authenticate" or "authenticated" or "authentication" or "authorize" or "authorization") return "auth";
        if (w is "realtime" or "live") return "realtime";
        foreach (var s in new[] { "ations", "ation", "ition", "ments", "ment", "ings", "ing", "ied", "ies", "ed", "es", "s" })
            if (w.Length > s.Length + 3 && w.EndsWith(s, StringComparison.Ordinal)) { w = w[..^s.Length]; break; }
        return w;
    }
    private static HashSet<string> Pieces(string s) { var l = Piece.Matches(s).Select(m => m.Value.ToLowerInvariant()).ToList(); var h = l.ToHashSet(StringComparer.Ordinal); for (int i = 1; i < l.Count; i++) h.Add(l[i - 1] + l[i]); return h; }
    private static bool Hit(HashSet<string> p, string w)
    {
        if (p.Contains(w)) return true;
        var rw = Root(w);
        return p.Any(x => (w.Length >= 4 && x.StartsWith(w, StringComparison.Ordinal)) || (x.Length >= 4 && w.Length >= 5 && w.StartsWith(x, StringComparison.Ordinal)) || (rw.Length >= 4 && Root(x) == rw));
    }

    /// <summary>Commits that belong to the feature: its words in the title, the text or a file name, or a change inside one of its functions.</summary>
    private static List<Change>? Commits(string root, List<List<string>> words, List<CodeGraph.Part> parts, List<CodeGraph.Part> known)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew(); var raw = CodeLinks.Run(root, 25000, "log", "--branches", "HEAD", "--no-merges", "-n", "4000", "--name-only", "--format=%x1e%H%x1f%ct%x1f%s%x1f%b%x1f", "--", "."); if (raw == null) return clock.ElapsedMilliseconds > 24000 ? null : new(); // too slow is not the same as no history
        var all = new List<(Change C, HashSet<string> Title, HashSet<string> Body, List<HashSet<string>> Paths)>();
        foreach (var e in raw.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = e.Split('\x1f'); if (p.Length < 5 || !long.TryParse(p[1], out var at)) continue; var files = p[4].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            all.Add((new(p[0], DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime, p[2], files), Pieces(p[2]), Pieces(p[3]), files.Take(60).Select(f => Pieces(Path.GetFileName(f))).ToList()));
        }
        if (all.Count == 0) return new();
        // a word that stands in most commits says little
        double Weight(List<string> w) => Math.Max(0.2, Math.Log((all.Count + 2.0) / (1 + all.Count(x => w.Any(f => Hit(x.Title, f) || x.Paths.Any(q => Hit(q, f)))))));
        var weights = words.Select(w => all.Any(x => w.Any(f => Hit(x.Title, f) || Hit(x.Body, f) || x.Paths.Any(q => Hit(q, f)))) ? Weight(w) : 0.1).ToList(); // a word no commit knows must not hide the others
        double sum = weights.Sum(); var by = all.ToDictionary(x => x.C.Hash, x => x.C);
        foreach (var x in all) { double s = 0; for (int i = 0; i < words.Count; i++) { double most = 0; for (int f = 0; f < words[i].Count; f++) { var w = words[i][f]; double less = f == 0 ? 1 : 0.8; if (Hit(x.Title, w)) most = Math.Max(most, less); else if (x.Paths.Count <= 25 && x.Paths.Any(q => Hit(q, w))) most = Math.Max(most, 0.6 * less); else if (Hit(x.Body, w)) most = Math.Max(most, 0.5 * less); } s += most * weights[i]; } x.C.Score = s / sum; }
        // a file that is named after the feature and holds its functions belongs to it as a whole
        var home = known.Where(p => p.Lines < 1500).Select(p => p.F.File).Distinct().Where(f => { var q = Pieces(Path.GetFileName(f)); return words.Any(w => w.Any(x => Hit(q, x))); }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var x in all) if (x.C.Files.Length <= 25 && x.C.Files.Any(home.Contains)) x.C.Score = Math.Max(x.C.Score, 0.45);
        // Git itself knows which commits changed the lines of a function, whatever their title says
        var fns = parts.Where(p => p.F.Kind == "function" && p.Lines is > 1 and < 500).Take(8).ToList(); double best = fns.Count > 0 ? fns.Max(p => p.Score) : 0;
        Parallel.ForEach(fns.Where(p => p.Score >= best * 0.4), new ParallelOptions { MaxDegreeOfParallelism = 3 }, p =>
        {
            var o = CodeLinks.Run(root, 15000, "log", "-s", "-n", "25", "--no-merges", "--format=%H", $"-L{p.F.Line},{p.F.Line + p.Lines - 1}:{p.F.File}"); if (o == null) return;
            foreach (var h in o.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) if (by.TryGetValue(h, out var c)) lock (c) { if (c.Fns.Add(p.F.Name) && c.Fns.Count == 1) c.Score += c.Files.Length > 25 ? 0.15 : 0.5; }
        });
        double top = all.Max(x => x.C.Score); return all.Select(x => x.C).Where(c => c.Score >= Math.Max(0.32, Math.Min(0.45, top * 0.35))).OrderByDescending(c => c.Score).Take(40).GroupBy(c => c.Title + c.At.ToString("yyyyMMddHH")).Select(g => g.First()).ToList();
    }

    private static HashSet<string> LinkedChats(Brain b, CodeProject? place)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (place == null || string.IsNullOrWhiteSpace(place.Root)) return ids;
        var root = place.Root.TrimEnd('\\', '/');
        foreach (var ch in b.List("c.member='' AND (lower(c.cwd)=lower($r) OR lower(c.cwd) LIKE lower($r)||'\\%' OR lower(c.cwd) LIKE lower($r)||'/%' OR EXISTS(SELECT 1 FROM repos rp WHERE rp.chat=c.id AND (lower(rp.root)=lower($r) OR lower(rp.root) LIKE lower($r)||'\\%' OR lower(rp.root) LIKE lower($r)||'/%')))", 100000, ("$r", root)))
            ids.Add(ch.Id);
        return ids;
    }

    /// <summary>The chat that was running when a commit was made.</summary>
    private static void Link(Brain b, string project, string root, List<Change> changes)
    {
        root = root.TrimEnd('\\', '/');
        if (changes.Count == 0 || (project == "" && root == "")) return;
        var cond = string.Join(" OR ", new[] {
            project != "" ? "c.project=$p COLLATE NOCASE" : "",
            root != "" ? "lower(c.cwd)=lower($r) OR lower(c.cwd) LIKE lower($r)||'\\%' OR lower(c.cwd) LIKE lower($r)||'/%' OR EXISTS(SELECT 1 FROM repos rp WHERE rp.chat=c.id AND (lower(rp.root)=lower($r) OR lower(rp.root) LIKE lower($r)||'\\%' OR lower(rp.root) LIKE lower($r)||'/%'))" : ""
        }.Where(x => x != ""));
        var chats = b.List($"c.member='' AND c.source IN ('Claude','Codex','Antigravity') AND ({cond})", 100000, ("$p", project), ("$r", root));
        var read = new Dictionary<string, List<Msg>>(); var names = Portions.Names(b); var parts = new Dictionary<string, Dictionary<string, string>>();
        foreach (var c in changes.OrderByDescending(c => c.Score).Take(30))
        {
            TimeSpan near = After;
            foreach (var ch in chats.Where(x => x.Started - Before <= c.At && x.Updated + After >= c.At).Take(12))
            {
                if (!read.TryGetValue(ch.Id, out var m)) read[ch.Id] = m = b.Messages(ch.Id);
                if (!parts.TryGetValue(ch.Id, out var pm)) parts[ch.Id] = pm = Portions.Of(b, ch, names);
                int i = m.FindLastIndex(x => x.Ts.Year > 2000 && x.Ts <= c.At + Before); if (i < 0 || c.At - m[i].Ts > near) continue;
                var part = pm.GetValueOrDefault(m[i].Key.Split("#c")[0]) ?? pm.GetValueOrDefault(m[i].Key, "");
                if (project != "" && pm.Count > 0 && !Portions.Fits(part, ch.Project, project, true)) continue;
                near = c.At - m[i].Ts; int ask = m.FindLastIndex(i, x => x.Role == "user"); c.Chat = ch; c.No = (ask >= 0 ? ask : i) + 1;
                // what the AI reported about it: its last words before the commit, or its first after it
                int told = m.FindLastIndex(i, i - Math.Max(ask, -1), x => x.Role != "user"); if (told < 0) told = m.FindIndex(i, x => x.Role != "user"); if (told >= 0 && m[told].Text != Sections.Locked && !Evidence.Recap.IsMatch(m[told].Text)) { c.Said = m[told]; c.SaidNo = told + 1; }
            }
        }
    }
}
