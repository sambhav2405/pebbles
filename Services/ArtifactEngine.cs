using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Pebbles.Services;

public record UserIdentityProfile(
    string FullName,
    string Headline,
    string Location,
    string Email,
    string Phone,
    string GithubUrl,
    string LinkedinUrl,
    string PortfolioUrl,
    string CollegeDegree,
    string Achievements,
    string PreferredTone,
    string DefaultResumeLinks,
    string UpdatedAt);

public record ExtractedNugget(
    string Kind,
    string Summary,
    string Before,
    string After,
    string Reason,
    List<string> EvidenceIds,
    bool CodeVerified);

public record ArtifactOutput(
    string Type,
    string ProjectId,
    string? EpochTag,
    string Markdown,
    string? PdfPath,
    int PdfPages,
    List<string> ValidationWarnings,
    List<string> EvidenceIds);

/// <summary>
/// Phase 4: Immutable Identity Profile, 2-Stage Chunked JSON Artifact Pipeline (with SHA-256 cache),
/// and Deterministic Markdown + PDF Rendering (Zero-Install Core compatible).
/// </summary>
public static class ArtifactEngine
{
    public const string SchemaSql = @"
CREATE TABLE IF NOT EXISTS user_profile(
    id INTEGER PRIMARY KEY CHECK (id=1),
    full_name TEXT NOT NULL DEFAULT '',
    headline TEXT NOT NULL DEFAULT '',
    location TEXT NOT NULL DEFAULT '',
    email TEXT NOT NULL DEFAULT '',
    phone TEXT NOT NULL DEFAULT '',
    github_url TEXT NOT NULL DEFAULT '',
    linkedin_url TEXT NOT NULL DEFAULT '',
    portfolio_url TEXT NOT NULL DEFAULT '',
    college_degree TEXT NOT NULL DEFAULT '',
    achievements TEXT NOT NULL DEFAULT '',
    preferred_tone TEXT NOT NULL DEFAULT 'technical',
    default_resume_links TEXT NOT NULL DEFAULT '',
    updated_at TEXT NOT NULL DEFAULT ''
);
CREATE TABLE IF NOT EXISTS artifact_chunk_cache(
    chunk_sha TEXT PRIMARY KEY,
    project_id TEXT NOT NULL,
    nuggets_json TEXT NOT NULL,
    created_at TEXT NOT NULL
) WITHOUT ROWID;";

    public static void Init(SqliteConnection c) => Brain.Exec(c, SchemaSql);

    public static UserIdentityProfile GetUserProfile(Brain brain)
    {
        using var c = brain.Open();
        Init(c);
        using var q = Brain.Cmd(c, "SELECT full_name,headline,location,email,phone,github_url,linkedin_url,portfolio_url,college_degree,achievements,preferred_tone,default_resume_links,updated_at FROM user_profile WHERE id=1");
        using var r = q.ExecuteReader();
        if (r.Read())
            return new UserIdentityProfile(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8), r.GetString(9), r.GetString(10), r.GetString(11), r.GetString(12));
        return new UserIdentityProfile("", "", "", "", "", "", "", "", "", "", "technical", "", "");
    }

    public static UserIdentityProfile UpdateUserProfile(Brain brain, Dictionary<string, string> fields)
    {
        var cur = GetUserProfile(brain);
        string V(string k, string d) => fields.TryGetValue(k, out var val) ? val.Trim() : d;
        var next = new UserIdentityProfile(
            V("full_name", cur.FullName), V("headline", cur.Headline), V("location", cur.Location),
            V("email", cur.Email), V("phone", cur.Phone), V("github_url", cur.GithubUrl),
            V("linkedin_url", cur.LinkedinUrl), V("portfolio_url", cur.PortfolioUrl),
            V("college_degree", cur.CollegeDegree), V("achievements", cur.Achievements),
            V("preferred_tone", cur.PreferredTone), V("default_resume_links", cur.DefaultResumeLinks),
            Brain.D(DateTime.UtcNow));

        using var c = brain.Open();
        Init(c);
        Brain.Exec(c,
            @"INSERT OR REPLACE INTO user_profile(id,full_name,headline,location,email,phone,github_url,linkedin_url,portfolio_url,college_degree,achievements,preferred_tone,default_resume_links,updated_at)
              VALUES(1,$fn,$hl,$loc,$em,$ph,$gh,$li,$pf,$cd,$ac,$pt,$dr,$ua)",
            ("$fn", next.FullName), ("$hl", next.Headline), ("$loc", next.Location), ("$em", next.Email),
            ("$ph", next.Phone), ("$gh", next.GithubUrl), ("$li", next.LinkedinUrl), ("$pf", next.PortfolioUrl),
            ("$cd", next.CollegeDegree), ("$ac", next.Achievements), ("$pt", next.PreferredTone),
            ("$dr", next.DefaultResumeLinks), ("$ua", next.UpdatedAt));
        return next;
    }

    // ---- Pass 1 + Pass 2 + Pass 3: Deterministic 2-Stage Pipeline ----
    private static List<ExtractedNugget> ExtractAndReduceNuggets(Brain brain, string projectIdOrName, string? epochTag)
    {
        using var c = brain.Open();
        Init(c);
        ProjectHierarchy.Init(c);
        ExecutionMap.Init(c);
        KnowledgeGraph.Init(c);

        var (proj, _) = ProjectHierarchy.ResolveFolderOrAlias(brain, projectIdOrName);
        var pid = proj.ProjectId;
        var ep = string.IsNullOrWhiteSpace(epochTag) ? "" : epochTag.Trim();

        var nuggets = new List<ExtractedNugget>();

        // 1. Execution footprints (code_verified = true)
        var fps = ExecutionMap.Query(brain, pid, epochTag: ep, limit: 100);
        foreach (var fp in fps)
        {
            var txt = string.IsNullOrEmpty(fp.DiffSummary) ? fp.ToolActionSummary : fp.DiffSummary;
            if (string.IsNullOrWhiteSpace(txt)) continue;
            var kind = Regex.IsMatch(txt, @"\b(fix|bug|crash|bottleneck|hang|stuck|leak|error)\b", RegexOptions.IgnoreCase)
                ? "problem_or_bottleneck"
                : Regex.IsMatch(txt, @"\b(switch|migrat|replace|pivot|instead of|moved from)\b", RegexOptions.IgnoreCase)
                ? "pivot_change"
                : "implemented_solution";
            nuggets.Add(new ExtractedNugget(kind, Scrubber.Clean(txt), "", "", "", new List<string> { fp.FootprintId }, fp.Status == "applied"));
        }

        // 2. Bi-temporal facts
        var facts = KnowledgeGraph.QueryFacts(brain, pid, limit: 100)
            .Concat(KnowledgeGraph.QueryFacts(brain, proj.CanonicalName, limit: 100))
            .GroupBy(f => f.Id).Select(g => g.First());
        foreach (var f in facts)
        {
            bool verified = fps.Any(fp => fp.ThreadId != "" && f.SessionId.Contains(fp.ThreadId));
            nuggets.Add(new ExtractedNugget("implemented_solution", Scrubber.Clean(f.FactText), "", "", "", new List<string> { f.Id }, verified));
        }

        // 3. Pass 2 Chunked Extraction from Scoped Threads (SHA-256 cached, Zero-Install deterministic)
        var scoped = ProjectHierarchy.SearchScoped(brain, pid, "", epochTag: ep, includeDiscussionOnly: false, limit: 40);
        foreach (var hit in scoped.Hits)
        {
            var chunkInput = $"{hit.ThreadId}|{hit.Title}|{hit.Snippet}";
            var sha = KnowledgeGraph.Sha256Hex(chunkInput);
            using (var q = Brain.Cmd(c, "SELECT nuggets_json FROM artifact_chunk_cache WHERE chunk_sha=$s", ("$s", sha)))
            {
                if (q.ExecuteScalar() is string cachedJson)
                {
                    var cached = JsonSerializer.Deserialize<List<ExtractedNugget>>(cachedJson);
                    if (cached != null) { nuggets.AddRange(cached); continue; }
                }
            }

            var chunkNuggets = DeterministicExtractFromText(hit.Title + "\n" + hit.Snippet, hit.ThreadId, hit.EvidenceIds);
            Brain.Exec(c, "INSERT OR REPLACE INTO artifact_chunk_cache(chunk_sha,project_id,nuggets_json,created_at) VALUES($s,$p,$j,$t)",
                ("$s", sha), ("$p", pid), ("$j", JsonSerializer.Serialize(chunkNuggets)), ("$t", Brain.D(DateTime.UtcNow)));
            nuggets.AddRange(chunkNuggets);
        }

        // Pass 3: Deduplicate & rank code_verified above chat_only
        return nuggets
            .Where(n => !string.IsNullOrWhiteSpace(n.Summary))
            .GroupBy(n => (n.Kind, n.Summary.ToLowerInvariant()))
            .Select(g => g.OrderByDescending(x => x.CodeVerified).First())
            .OrderByDescending(n => n.CodeVerified)
            .ToList();
    }

    private static List<ExtractedNugget> DeterministicExtractFromText(string text, string threadId, List<string> fpIds)
    {
        var list = new List<ExtractedNugget>();
        bool codeVerified = fpIds.Count > 0;
        var ev = new List<string> { threadId };
        ev.AddRange(fpIds);
        foreach (var raw in text.Split('\n'))
        {
            var line = Scrubber.Clean(raw.Trim());
            if (line.Length < 15) continue;
            string kind = "implemented_solution";
            if (Regex.IsMatch(line, @"\b(vision|purpose|goal|built for|aim)\b", RegexOptions.IgnoreCase)) kind = "vision_statement";
            else if (Regex.IsMatch(line, @"\b(stuck|bottleneck|fail|crash|bug|problem|issue|blocked)\b", RegexOptions.IgnoreCase)) kind = "problem_or_bottleneck";
            else if (Regex.IsMatch(line, @"\b(pivot|replaced|switched|instead of|moved from)\b", RegexOptions.IgnoreCase)) kind = "pivot_change";
            else if (Regex.IsMatch(line, @"\b(learn|discover|sqlite|onnx|vllm|fts5|aes|bitemporal)\b", RegexOptions.IgnoreCase)) kind = "new_tech_discovered";
            else if (Regex.IsMatch(line, @"\b(daily|user value|workflow|fast|instant)\b", RegexOptions.IgnoreCase)) kind = "daily_use_value";
            else if (Regex.IsMatch(line, @"\b(future|roadmap|next|v2|upcoming|planned)\b", RegexOptions.IgnoreCase)) kind = "future_scope";
            else if (Regex.IsMatch(line, @"\b(\d+%|\d+ ms|\d+x|fps|latency|throughput)\b", RegexOptions.IgnoreCase)) kind = "metric_or_outcome";
            list.Add(new ExtractedNugget(kind, Brain.First(line, 180), "", "", "", ev, codeVerified));
        }
        return list.Take(6).ToList();
    }

    public static ArtifactOutput GenerateArtifact(
        Brain brain,
        string type,
        string? projectIdOrName = null,
        string? epochTag = null,
        string? outputPdfPath = null,
        string tone = "technical",
        string customOutline = "",
        bool includePersonalProfile = true)
    {
        if (brain.Parts != null) includePersonalProfile = false;
        if (!includePersonalProfile && type == "resume_1page")
            throw new UnauthorizedAccessException("A resume with personal details is made only inside the Pebbles app.");
        var profile = includePersonalProfile
            ? GetUserProfile(brain)
            : new UserIdentityProfile("", "", "", "", "", "", "", "", "", "", tone, "", "");
        var warnings = new List<string>();
        var allEvidence = new HashSet<string>();

        if (includePersonalProfile && type is "resume_1page" or "linkedin_post")
        {
            if (string.IsNullOrWhiteSpace(profile.GithubUrl)) warnings.Add("Missing required GitHub URL in user_profile.");
            if (string.IsNullOrWhiteSpace(profile.Email) && string.IsNullOrWhiteSpace(profile.Phone)) warnings.Add("Missing required email/phone in user_profile.");
        }

        string pid = "";
        string projTitle = "All Projects";
        List<ExtractedNugget> nuggets = new();
        List<ExecutionFootprint> footprints = new();

        if (!string.IsNullOrWhiteSpace(projectIdOrName))
        {
            var (proj, _) = ProjectHierarchy.ResolveFolderOrAlias(brain, projectIdOrName);
            pid = proj.ProjectId;
            projTitle = proj.CanonicalName;
            nuggets = ExtractAndReduceNuggets(brain, pid, epochTag);
            footprints = ExecutionMap.Query(brain, pid, epochTag: epochTag ?? "", limit: 50);
        }
        else
        {
            // Aggregate across active projects
            using var c = brain.Open();
            ProjectHierarchy.Init(c);
            using var pq = Brain.Cmd(c, "SELECT project_id FROM projects WHERE status='active' LIMIT 5");
            using var pr = pq.ExecuteReader();
            var pids = new List<string>();
            while (pr.Read()) pids.Add(pr.GetString(0));
            foreach (var p in pids)
            {
                nuggets.AddRange(ExtractAndReduceNuggets(brain, p, epochTag));
                footprints.AddRange(ExecutionMap.Query(brain, p, epochTag: epochTag ?? "", limit: 20));
            }
        }

        foreach (var n in nuggets) foreach (var e in n.EvidenceIds) allEvidence.Add(e);
        foreach (var fp in footprints) allEvidence.Add(fp.FootprintId);

        string md;
        int pdfPages = 0;

        switch (type)
        {
            case "resume_1page":
                (md, pdfPages) = BuildResume1Page(profile, projTitle, nuggets, footprints, outputPdfPath);
                break;
            case "project_dossier":
                (md, pdfPages) = BuildProjectDossier(projTitle, pid, epochTag, nuggets, footprints, outputPdfPath);
                break;
            case "linkedin_post":
                md = BuildLinkedInPost(profile, projTitle, nuggets, footprints, tone);
                break;
            case "custom_brief":
                (md, pdfPages) = BuildCustomBrief(projTitle, nuggets, footprints, customOutline, outputPdfPath);
                break;
            default:
                throw new ArgumentException($"Unknown artifact type '{type}'. Expected resume_1page|project_dossier|linkedin_post|custom_brief.");
        }

        return new ArtifactOutput(type, pid, epochTag, md, outputPdfPath, pdfPages, warnings, allEvidence.Take(40).ToList());
    }

    private static (string Markdown, int Pages) BuildResume1Page(
        UserIdentityProfile prof, string projTitle, List<ExtractedNugget> nuggets, List<ExecutionFootprint> fps, string? pdfPath)
    {
        var name = string.IsNullOrWhiteSpace(prof.FullName) ? "Candidate Name" : prof.FullName;
        var headline = string.IsNullOrWhiteSpace(prof.Headline) ? "Software Engineer" : prof.Headline;
        var contactParts = new[] { prof.Location, prof.Email, prof.Phone, prof.GithubUrl, prof.LinkedinUrl, prof.PortfolioUrl }
            .Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        var contactLine = string.Join(" | ", contactParts);

        var bullets = nuggets.Select(n => $"{(n.CodeVerified ? "[Verified] " : "")}{n.Summary}").Distinct().Take(10).ToList();
        if (bullets.Count == 0)
            bullets.Add($"Built and shipped {projTitle} with verified execution footprints.");

        // Enforce strict 1-page PDF limit by trimming lowest-priority bullets
        int pages = 1;
        while (bullets.Count > 2)
        {
            var pdf = RenderResumePdf(name, headline, contactLine, prof, projTitle, bullets);
            pages = pdf.GetPageCount();
            if (pages <= 1)
            {
                if (!string.IsNullOrWhiteSpace(pdfPath)) pdf.Save(pdfPath);
                break;
            }
            bullets.RemoveAt(bullets.Count - 1);
        }
        if (!string.IsNullOrWhiteSpace(pdfPath) && !File.Exists(pdfPath))
        {
            var pdf = RenderResumePdf(name, headline, contactLine, prof, projTitle, bullets);
            pages = pdf.GetPageCount();
            pdf.Save(pdfPath);
        }

        var sb = new StringBuilder();
        sb.AppendLine($"# {name}");
        sb.AppendLine($"**{headline}**");
        if (contactLine != "") sb.AppendLine(contactLine);
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(prof.CollegeDegree))
            sb.AppendLine($"## Education\n- {prof.CollegeDegree}\n");
        sb.AppendLine($"## Verified Engineering Impact ({projTitle})");
        foreach (var b in bullets) sb.AppendLine($"- {b}");
        if (!string.IsNullOrWhiteSpace(prof.Achievements))
            sb.AppendLine($"\n## Achievements\n- {prof.Achievements}");
        return (sb.ToString(), pages);
    }

    private static PdfWriter RenderResumePdf(string name, string headline, string contactLine, UserIdentityProfile prof, string projTitle, List<string> bullets)
    {
        var pdf = new PdfWriter();
        pdf.AddH1(name);
        pdf.AddMeta(headline);
        if (contactLine != "") pdf.AddMeta(contactLine);
        if (!string.IsNullOrWhiteSpace(prof.CollegeDegree))
        {
            pdf.AddH2("Education");
            pdf.AddBullet(prof.CollegeDegree);
        }
        pdf.AddH2($"Verified Engineering Impact - {projTitle}");
        foreach (var b in bullets) pdf.AddBullet(b);
        if (!string.IsNullOrWhiteSpace(prof.Achievements))
        {
            pdf.AddH2("Achievements");
            pdf.AddBullet(prof.Achievements);
        }
        return pdf;
    }

    private static (string Markdown, int Pages) BuildProjectDossier(
        string projTitle, string pid, string? epochTag, List<ExtractedNugget> nuggets, List<ExecutionFootprint> fps, string? pdfPath)
    {
        List<string> Pick(string kind, string fallback)
        {
            var hits = nuggets.Where(n => n.Kind == kind).Select(n => $"{n.Summary} ({string.Join(",", n.EvidenceIds.Take(2))})").ToList();
            return hits.Count > 0 ? hits : new List<string> { fallback };
        }

        var vision = Pick("vision_statement", $"Build and evolve {projTitle} with verifiable execution history.");
        var daily = Pick("daily_use_value", $"Delivers reliable daily workflow utility for {projTitle} users.");
        var pivots = Pick("pivot_change", "Iterative architecture refinements tracked via execution footprints.");
        var bottlenecks = Pick("problem_or_bottleneck", "Resolved build/runtime bottlenecks documented in execution footprints.");
        var newTech = Pick("new_tech_discovered", "Applied SQLite/FTS5, bi-temporal modeling, and deterministic tooling.");
        var future = Pick("future_scope", "Expand automated evaluation coverage and team sync workflows.");

        var sb = new StringBuilder();
        sb.AppendLine($"# Project Dossier: {projTitle}{(string.IsNullOrWhiteSpace(epochTag) ? "" : $" ({epochTag})")}");
        sb.AppendLine($"Project ID: `{pid}` | Generated: {Brain.D(DateTime.UtcNow)}\n");

        void Sec(string title, IEnumerable<string> items)
        {
            sb.AppendLine($"## {title}");
            foreach (var it in items) sb.AppendLine($"- {it}");
            sb.AppendLine();
        }

        Sec("1. Vision & Core Purpose", vision);
        Sec("2. Daily Use & Practical User Value", daily);
        Sec("3. System Architecture & Tech Stack (Plus Key Pivots)", nuggets.Where(n => n.Kind == "implemented_solution").Take(8).Select(n => n.Summary).Concat(pivots));
        Sec("4. Major Problems, Bottlenecks & Where We Got Stuck", bottlenecks);
        Sec("5. New Technologies Discovered & Key Learnings", newTech);

        sb.AppendLine("## 6. Execution Ledger");
        sb.AppendLine($"- Total verified footprints: {fps.Count(f => f.Status == "applied")} | Total footprints: {fps.Count}");
        foreach (var fp in fps.Take(15))
            sb.AppendLine($"- [{fp.Timestamp}] `{fp.FootprintId}` ({fp.Status}): {(fp.DiffSummary != "" ? fp.DiffSummary : fp.ToolActionSummary)} | files: {fp.TouchedFilesJson}");
        sb.AppendLine();

        Sec("7. Future Scope & Roadmap", future);

        sb.AppendLine("## 8. Appendix: Evidence Index");
        foreach (var n in nuggets.Take(25))
            sb.AppendLine($"- [{(n.CodeVerified ? "CODE" : "CHAT")}] {string.Join(", ", n.EvidenceIds)}: {Brain.First(n.Summary, 100)}");

        var md = sb.ToString();
        int pages = 0;
        if (!string.IsNullOrWhiteSpace(pdfPath))
        {
            var pdf = new PdfWriter();
            foreach (var line in md.Split('\n'))
            {
                var t = line.TrimEnd();
                if (t.StartsWith("# ")) pdf.AddH1(t[2..]);
                else if (t.StartsWith("## ")) pdf.AddH2(t[3..]);
                else if (t.StartsWith("- ")) pdf.AddBullet(t[2..]);
                else if (t != "") pdf.AddBody(t);
            }
            pages = pdf.GetPageCount();
            pdf.Save(pdfPath);
        }
        return (md, pages);
    }

    private static string BuildLinkedInPost(UserIdentityProfile prof, string projTitle, List<ExtractedNugget> nuggets, List<ExecutionFootprint> fps, string tone)
    {
        bool techTone = !string.Equals(tone, "founder", StringComparison.OrdinalIgnoreCase);
        var hook = techTone
            ? $"How we engineered {projTitle} to solve real context & execution drift:"
            : $"What building {projTitle} taught me about shipping products that actually work:";
        var problem = nuggets.FirstOrDefault(n => n.Kind == "problem_or_bottleneck")?.Summary ?? $"Keeping architecture and real code state aligned across dozens of iterations.";
        var insight = nuggets.FirstOrDefault(n => n.Kind == "implemented_solution")?.Summary ?? $"Grounded every decision in verifiable execution footprints.";
        var outcome = $"Verified {fps.Count(f => f.Status == "applied")} applied changes in the codebase.";
        var gh = string.IsNullOrWhiteSpace(prof.GithubUrl) ? "" : $"\nRepo / Profile: {prof.GithubUrl}";

        return $"{hook}\n\nProblem: {problem}\n\n{(techTone ? "Technical Insight" : "What Changed")}: {insight}\n\nVerified Outcome: {outcome}{gh}\n\nWhat's your biggest bottleneck when scaling a project?\n\n#SoftwareEngineering #BuildInPublic #AI #DeveloperTools";
    }

    private static (string Markdown, int Pages) BuildCustomBrief(string projTitle, List<ExtractedNugget> nuggets, List<ExecutionFootprint> fps, string outline, string? pdfPath)
    {
        var sections = string.IsNullOrWhiteSpace(outline)
            ? new[] { "Overview", "Verified Execution", "Key Takeaways" }
            : outline.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var sb = new StringBuilder($"# Custom Brief: {projTitle}\n\n");
        foreach (var s in sections)
        {
            sb.AppendLine($"## {s}");
            foreach (var n in nuggets.Take(5)) sb.AppendLine($"- {n.Summary}");
            sb.AppendLine();
        }
        var md = sb.ToString();
        int pages = 0;
        if (!string.IsNullOrWhiteSpace(pdfPath))
        {
            var pdf = new PdfWriter();
            foreach (var line in md.Split('\n'))
            {
                var t = line.TrimEnd();
                if (t.StartsWith("# ")) pdf.AddH1(t[2..]);
                else if (t.StartsWith("## ")) pdf.AddH2(t[3..]);
                else if (t.StartsWith("- ")) pdf.AddBullet(t[2..]);
                else if (t != "") pdf.AddBody(t);
            }
            pages = pdf.GetPageCount();
            pdf.Save(pdfPath);
        }
        return (md, pages);
    }
}
