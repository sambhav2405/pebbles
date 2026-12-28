using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Pebbles.Services;

public record ProjectNode(string ProjectId, string CanonicalName, string LineageId, string Status, bool IsUserLocked, string CreatedAt, string UpdatedAt);
public record ComponentNode(string ComponentId, string ProjectId, string DisplayName, string FolderPath, string GitRemoteUrl, string Platform, string? MergedIntoComponentId, bool IsUserLocked);
public record EpochNode(string EpochId, string LineageId, string ProjectId, string EpochTag, string StartAt, string EndAt, string Description, bool IsDefaultActive);
public record ThreadMeta(string ThreadId, string ProjectId, string ComponentId, string LineageId, string EpochTag, string ThreadKind, double ScopeConfidence, bool IsScopeLocked);
public record ScopedHit(string ThreadId, string Title, string ProjectId, string ComponentId, string EpochTag, string ThreadKind, double ScopeConfidence, double Score, string Snippet, List<string> EvidenceIds);
public record ScopedSearchResult(string ProjectId, string? EpochTag, bool LowConfidence, string Warning, List<ScopedHit> Hits);

/// <summary>
/// Phase 1: Hierarchical Project Clustering, Lineage & Epochs, Discussion-Only Filtering,
/// and Strict Query-Time Scope Locking.
/// </summary>
public static class ProjectHierarchy
{
    public const string SchemaSql = @"
CREATE TABLE IF NOT EXISTS projects(
    project_id TEXT PRIMARY KEY,
    canonical_name TEXT NOT NULL,
    lineage_id TEXT NOT NULL DEFAULT '',
    status TEXT NOT NULL DEFAULT 'active',
    is_user_locked INTEGER NOT NULL DEFAULT 0,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS project_components(
    component_id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL,
    display_name TEXT NOT NULL,
    folder_path TEXT NOT NULL DEFAULT '',
    git_remote_url TEXT NOT NULL DEFAULT '',
    platform TEXT NOT NULL DEFAULT 'other',
    merged_into_component_id TEXT NULL,
    is_user_locked INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS pc_proj_idx ON project_components(project_id);
CREATE TABLE IF NOT EXISTS project_epochs(
    epoch_id TEXT PRIMARY KEY,
    lineage_id TEXT NOT NULL,
    project_id TEXT NOT NULL,
    epoch_tag TEXT NOT NULL,
    start_at TEXT NOT NULL DEFAULT '',
    end_at TEXT NOT NULL DEFAULT '',
    description TEXT NOT NULL DEFAULT '',
    is_default_active INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS pe_lineage_idx ON project_epochs(lineage_id, epoch_tag);
CREATE TABLE IF NOT EXISTS thread_metadata(
    thread_id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL DEFAULT '',
    component_id TEXT NOT NULL DEFAULT '',
    lineage_id TEXT NOT NULL DEFAULT '',
    epoch_tag TEXT NOT NULL DEFAULT '',
    thread_kind TEXT NOT NULL DEFAULT 'unknown',
    scope_confidence REAL NOT NULL DEFAULT 0.0,
    is_scope_locked INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS tm_scope_idx ON thread_metadata(project_id, component_id, epoch_tag, thread_kind);
CREATE TABLE IF NOT EXISTS project_aliases(
    alias_id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL,
    alias TEXT NOT NULL,
    kind TEXT NOT NULL DEFAULT 'name'
);
CREATE INDEX IF NOT EXISTS pa_alias_idx ON project_aliases(lower(alias));
CREATE TABLE IF NOT EXISTS project_suggestions(
    id TEXT PRIMARY KEY,
    kind TEXT NOT NULL,
    title TEXT NOT NULL,
    detail TEXT NOT NULL,
    source_ids TEXT NOT NULL DEFAULT '',
    target_id TEXT NOT NULL DEFAULT '',
    status TEXT NOT NULL DEFAULT 'pending',
    created_at TEXT NOT NULL
);";

    public static void Init(SqliteConnection c) => Brain.Exec(c, SchemaSql);

    public static string DeterministicId(string prefix, string seed)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed.ToLowerInvariant()))).ToLowerInvariant();
        return $"{prefix}_{hash[..10]}";
    }

    private static readonly string[] ManifestMarkers = { ".sln", ".csproj", "package.json", "build.gradle", "build.gradle.kts", "project.godot", ".uproject", "Cargo.toml", "pyproject.toml" };

    public static string DetectPlatform(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return "other";
        var p = folderPath.ToLowerInvariant();
        if (p.Contains("android") || Directory.Exists(Path.Combine(folderPath, "app")) && File.Exists(Path.Combine(folderPath, "build.gradle"))) return "android";
        if (Directory.Exists(folderPath))
        {
            if (Directory.GetFiles(folderPath, "*.uproject").Length > 0 || File.Exists(Path.Combine(folderPath, "project.godot"))) return "game";
            if (Directory.GetFiles(folderPath, "*.csproj").Length > 0 || Directory.GetFiles(folderPath, "*.sln").Length > 0) return "windows";
            if (File.Exists(Path.Combine(folderPath, "package.json"))) return "web";
        }
        if (p.Contains("backend") || p.Contains("server") || p.Contains("api")) return "backend";
        return "other";
    }

    public static bool HasProjectMarker(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return false;
        foreach (var m in ManifestMarkers)
        {
            if (m.StartsWith("."))
            {
                if (Directory.GetFiles(folderPath, "*" + m).Length > 0) return true;
            }
            else if (File.Exists(Path.Combine(folderPath, m))) return true;
        }
        return Directory.Exists(Path.Combine(folderPath, ".git"));
    }

    public static ProjectNode EnsureProject(SqliteConnection c, string canonicalName, string lineageId = "", bool userLocked = false)
    {
        Init(c);
        canonicalName = canonicalName.Trim();
        using (var q = Brain.Cmd(c, "SELECT project_id,canonical_name,lineage_id,status,is_user_locked,created_at,updated_at FROM projects WHERE lower(canonical_name)=lower($n) OR project_id=$n LIMIT 1", ("$n", canonicalName)))
        using (var r = q.ExecuteReader())
        {
            if (r.Read())
                return new ProjectNode(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0, r.GetString(5), r.GetString(6));
        }

        var now = Brain.D(DateTime.UtcNow);
        var pid = DeterministicId("prj", canonicalName);
        var lid = string.IsNullOrWhiteSpace(lineageId) ? DeterministicId("lin", canonicalName) : lineageId.Trim();
        Brain.Exec(c,
            "INSERT OR IGNORE INTO projects(project_id,canonical_name,lineage_id,status,is_user_locked,created_at,updated_at) VALUES($id,$n,$l,'active',$lk,$ca,$ua)",
            ("$id", pid), ("$n", canonicalName), ("$l", lid), ("$lk", userLocked ? 1 : 0), ("$ca", now), ("$ua", now));
        return new ProjectNode(pid, canonicalName, lid, "active", userLocked, now, now);
    }

    public static ComponentNode EnsureComponent(SqliteConnection c, string projectId, string displayName, string folderPath = "", string gitRemoteUrl = "", string platform = "", bool userLocked = false)
    {
        Init(c);
        var normPath = string.IsNullOrWhiteSpace(folderPath) ? "" : Path.GetFullPath(folderPath.Trim()).TrimEnd('\\', '/');
        if (normPath != "")
        {
            using var q = Brain.Cmd(c, "SELECT component_id,project_id,display_name,folder_path,git_remote_url,platform,merged_into_component_id,is_user_locked FROM project_components WHERE lower(folder_path)=lower($fp) LIMIT 1", ("$fp", normPath));
            using var r = q.ExecuteReader();
            if (r.Read())
                return new ComponentNode(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetInt64(7) != 0);
        }

        var cid = DeterministicId("cmp", $"{projectId}|{normPath}|{displayName}");
        var plat = string.IsNullOrWhiteSpace(platform) ? DetectPlatform(normPath) : platform;
        Brain.Exec(c,
            "INSERT OR REPLACE INTO project_components(component_id,project_id,display_name,folder_path,git_remote_url,platform,merged_into_component_id,is_user_locked) VALUES($id,$pid,$dn,$fp,$git,$pl,NULL,$lk)",
            ("$id", cid), ("$pid", projectId), ("$dn", displayName.Trim()), ("$fp", normPath), ("$git", gitRemoteUrl.Trim()), ("$pl", plat), ("$lk", userLocked ? 1 : 0));
        return new ComponentNode(cid, projectId, displayName.Trim(), normPath, gitRemoteUrl.Trim(), plat, null, userLocked);
    }

    public static EpochNode EnsureEpoch(SqliteConnection c, string projectId, string lineageId, string epochTag, string startAt = "", string endAt = "", string description = "", bool isDefaultActive = false)
    {
        Init(c);
        var eid = DeterministicId("ep", $"{lineageId}|{projectId}|{epochTag}");
        if (isDefaultActive)
            Brain.Exec(c, "UPDATE project_epochs SET is_default_active=0 WHERE lineage_id=$l", ("$l", lineageId));
        Brain.Exec(c,
            "INSERT OR REPLACE INTO project_epochs(epoch_id,lineage_id,project_id,epoch_tag,start_at,end_at,description,is_default_active) VALUES($id,$l,$p,$t,$s,$e,$d,$a)",
            ("$id", eid), ("$l", lineageId), ("$p", projectId), ("$t", epochTag.Trim()), ("$s", startAt), ("$e", endAt), ("$d", description), ("$a", isDefaultActive ? 1 : 0));
        return new EpochNode(eid, lineageId, projectId, epochTag.Trim(), startAt, endAt, description, isDefaultActive);
    }

    public static void AddAlias(SqliteConnection c, string projectId, string alias, string kind = "name")
    {
        Init(c);
        var aid = DeterministicId("als", $"{projectId}|{alias}");
        Brain.Exec(c, "INSERT OR REPLACE INTO project_aliases(alias_id,project_id,alias,kind) VALUES($id,$pid,$al,$k)",
            ("$id", aid), ("$pid", projectId), ("$al", alias.Trim()), ("$k", kind));
    }

    public static void SetThreadMetadata(SqliteConnection c, string threadId, string projectId, string componentId, string lineageId, string epochTag, string threadKind, double confidence, bool lockScope = false)
    {
        Init(c);
        // Never overwrite a user-locked thread scope unless lockScope=true explicitly
        using (var chk = Brain.Cmd(c, "SELECT is_scope_locked FROM thread_metadata WHERE thread_id=$t", ("$t", threadId)))
        {
            if (chk.ExecuteScalar() is long lk && lk == 1 && !lockScope) return;
        }
        Brain.Exec(c,
            "INSERT OR REPLACE INTO thread_metadata(thread_id,project_id,component_id,lineage_id,epoch_tag,thread_kind,scope_confidence,is_scope_locked) VALUES($t,$p,$c,$l,$e,$k,$cf,$lk)",
            ("$t", threadId), ("$p", projectId), ("$c", componentId), ("$l", lineageId), ("$e", epochTag), ("$k", threadKind), ("$cf", confidence), ("$lk", lockScope ? 1 : 0));
    }

    /// <summary>
    /// Classifies a thread's kind based on execution footprints or message signals.
    /// </summary>
    public static string ClassifyThreadKind(SqliteConnection c, string threadId, string titleAndMessages)
    {
        using (var q = Brain.Cmd(c, "SELECT COUNT(*) FROM execution_footprints WHERE thread_id=$t AND status='applied'", ("$t", threadId)))
        {
            if (Convert.ToInt64(q.ExecuteScalar() ?? 0L) > 0) return "execution";
        }
        if (Regex.IsMatch(titleAndMessages, @"\b(release|deploy|publish|playstore|msix|ci/cd|tag v\d)\b", RegexOptions.IgnoreCase))
            return "ops_release";
        if (Regex.IsMatch(titleAndMessages, @"\b(architecture|schema|spec|rfc|design doc|roadmap|phase \d)\b", RegexOptions.IgnoreCase))
            return "design_spec";
        return "discussion_only";
    }

    /// <summary>
    /// Resolves a folder/repo or alias into a ProjectNode + ComponentNode, respecting parent-folder isolation
    /// (e.g. Small Apps/QR Drop and Small Apps/Jharokha stay separate unless explicitly merged).
    /// </summary>
    public static (ProjectNode Project, ComponentNode? Component) ResolveFolderOrAlias(Brain brain, string nameOrPath)
    {
        using var c = brain.Open();
        Init(c);
        var q = nameOrPath.Trim();
        var norm = q.Contains('\\') || q.Contains('/') ? Path.GetFullPath(q).TrimEnd('\\', '/') : "";

        // 1. Exact folder match in project_components (highest priority)
        if (norm != "")
        {
            using var cmd = Brain.Cmd(c, "SELECT component_id,project_id,display_name,folder_path,git_remote_url,platform,merged_into_component_id,is_user_locked FROM project_components WHERE lower(folder_path)=lower($fp) LIMIT 1", ("$fp", norm));
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                var cmp = new ComponentNode(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetInt64(7) != 0);
                var prj = GetProjectById(c, cmp.ProjectId)!;
                return (prj, cmp);
            }
        }

        // 2. Alias / canonical name match
        using (var cmd = Brain.Cmd(c,
            @"SELECT p.project_id,p.canonical_name,p.lineage_id,p.status,p.is_user_locked,p.created_at,p.updated_at
              FROM projects p LEFT JOIN project_aliases a ON a.project_id=p.project_id
              WHERE lower(p.canonical_name)=lower($q) OR lower(p.project_id)=lower($q) OR lower(a.alias)=lower($q) LIMIT 1", ("$q", q)))
        using (var r = cmd.ExecuteReader())
        {
            if (r.Read())
            {
                var prj = new ProjectNode(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0, r.GetString(5), r.GetString(6));
                return (prj, null);
            }
        }

        // 3. New project from leaf folder name (never collapsing parent container folders)
        var leaf = norm != "" ? Path.GetFileName(norm) : q;
        var created = EnsureProject(c, leaf);
        ComponentNode? comp = norm != "" ? EnsureComponent(c, created.ProjectId, leaf, norm) : null;
        return (created, comp);
    }

    public static ProjectNode? GetProjectById(SqliteConnection c, string projectId)
    {
        using var cmd = Brain.Cmd(c, "SELECT project_id,canonical_name,lineage_id,status,is_user_locked,created_at,updated_at FROM projects WHERE project_id=$id", ("$id", projectId));
        using var r = cmd.ExecuteReader();
        return r.Read() ? new ProjectNode(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0, r.GetString(5), r.GetString(6)) : null;
    }

    public static string MergeProjects(Brain brain, string targetProjectId, IEnumerable<string> sourceProjectIds)
    {
        using var c = brain.Open();
        Init(c);
        var target = GetProjectById(c, targetProjectId) ?? EnsureProject(c, targetProjectId, userLocked: true);
        int moved = 0;
        using var t = c.BeginTransaction();
        foreach (var src in sourceProjectIds.Where(s => !string.IsNullOrWhiteSpace(s) && s != target.ProjectId))
        {
            var srcProj = GetProjectById(c, src);
            if (srcProj != null)
                AddAlias(c, target.ProjectId, srcProj.CanonicalName, "merged_project");
            Brain.Exec(c, "UPDATE project_components SET project_id=$tp, is_user_locked=1 WHERE project_id=$sp", ("$tp", target.ProjectId), ("$sp", src));
            Brain.Exec(c, "UPDATE thread_metadata SET project_id=$tp, lineage_id=$tl, is_scope_locked=1 WHERE project_id=$sp", ("$tp", target.ProjectId), ("$tl", target.LineageId), ("$sp", src));
            Brain.Exec(c, "UPDATE projects SET status='merged', updated_at=$u WHERE project_id=$sp", ("$u", Brain.D(DateTime.UtcNow)), ("$sp", src));
            moved++;
        }
        Brain.Exec(c, "UPDATE projects SET is_user_locked=1, updated_at=$u WHERE project_id=$tp", ("$u", Brain.D(DateTime.UtcNow)), ("$tp", target.ProjectId));
        t.Commit();
        return $"Merged {moved} project(s) into {target.CanonicalName} ({target.ProjectId}).";
    }

    public static string SplitProject(Brain brain, string projectId, IEnumerable<string> componentIds)
    {
        using var c = brain.Open();
        Init(c);
        int splitCount = 0;
        foreach (var cid in componentIds.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            using var q = Brain.Cmd(c, "SELECT display_name, folder_path FROM project_components WHERE component_id=$c AND project_id=$p", ("$c", cid), ("$p", projectId));
            using var r = q.ExecuteReader();
            if (!r.Read()) continue;
            var name = r.GetString(0);
            var child = EnsureProject(c, name, userLocked: true);
            Brain.Exec(c, "UPDATE project_components SET project_id=$np, is_user_locked=1 WHERE component_id=$c", ("$np", child.ProjectId), ("$c", cid));
            Brain.Exec(c, "UPDATE thread_metadata SET project_id=$np, lineage_id=$nl, is_scope_locked=1 WHERE component_id=$c", ("$np", child.ProjectId), ("$nl", child.LineageId), ("$c", cid));
            splitCount++;
        }
        return $"Split {splitCount} component(s) from {projectId} into standalone locked projects.";
    }

    public static string ListHierarchyText(Brain brain)
    {
        using var c = brain.Open();
        Init(c);
        var sb = new StringBuilder();
        using var pq = Brain.Cmd(c, "SELECT project_id,canonical_name,lineage_id,status,is_user_locked FROM projects WHERE status='active' ORDER BY canonical_name");
        using var pr = pq.ExecuteReader();
        while (pr.Read())
        {
            var pid = pr.GetString(0);
            sb.AppendLine($"- **{pr.GetString(1)}** (`{pid}`, lineage=`{pr.GetString(2)}`{(pr.GetInt64(4) != 0 ? ", LOCKED" : "")})");
            using var cq = Brain.Cmd(c, "SELECT component_id,display_name,platform,folder_path FROM project_components WHERE project_id=$p", ("$p", pid));
            using var cr = cq.ExecuteReader();
            while (cr.Read())
                sb.AppendLine($"  - Component `{cr.GetString(0)}`: {cr.GetString(1)} [{cr.GetString(2)}] ({cr.GetString(3)})");
            using var eq = Brain.Cmd(c, "SELECT epoch_tag,start_at,end_at,is_default_active FROM project_epochs WHERE project_id=$p", ("$p", pid));
            using var er = eq.ExecuteReader();
            while (er.Read())
                sb.AppendLine($"  - Epoch `{er.GetString(0)}` ({er.GetString(1)}..{er.GetString(2)}){(er.GetInt64(3) != 0 ? " [ACTIVE]" : "")}");
        }
        return sb.Length == 0 ? "No hierarchical projects indexed yet." : sb.ToString();
    }

    /// <summary>
    /// Strict Query-Time Scope Locking: filters by project_id (+ component_id, epoch_tag) BEFORE ranking.
    /// Never falls back to unrelated projects when matches are weak.
    /// </summary>
    public static ScopedSearchResult SearchScoped(
        Brain brain,
        string projectIdOrName,
        string query,
        string componentId = "",
        string epochTag = "",
        bool includeDiscussionOnly = false,
        int limit = 8)
    {
        using var c = brain.Open();
        Init(c);
        ExecutionMap.Init(c);

        // Resolve canonical project_id if name/alias passed
        string resolvedPid = projectIdOrName.Trim();
        using (var pq = Brain.Cmd(c,
            "SELECT p.project_id FROM projects p LEFT JOIN project_aliases a ON a.project_id=p.project_id WHERE lower(p.project_id)=lower($q) OR lower(p.canonical_name)=lower($q) OR lower(a.alias)=lower($q) LIMIT 1",
            ("$q", resolvedPid)))
        {
            if (pq.ExecuteScalar() is string found) resolvedPid = found;
        }

        var where = new List<string> { "tm.project_id=$pid" };
        var args = new List<(string, object?)> { ("$pid", resolvedPid) };
        if (!string.IsNullOrWhiteSpace(componentId))
        {
            where.Add("tm.component_id=$cid");
            args.Add(("$cid", componentId.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(epochTag))
        {
            where.Add("tm.epoch_tag=$ep");
            args.Add(("$ep", epochTag.Trim()));
        }
        if (!includeDiscussionOnly)
        {
            where.Add("tm.thread_kind <> 'discussion_only'");
        }

        // Pull strictly scoped candidate threads BEFORE FTS/text ranking
        var scoped = new List<(string Id, string Title, string Comp, string Ep, string Kind, double Conf)>();
        var sql = $"SELECT c.id, c.title, tm.component_id, tm.epoch_tag, tm.thread_kind, tm.scope_confidence FROM thread_metadata tm JOIN chats c ON c.id=tm.thread_id WHERE {string.Join(" AND ", where)}";
        using (var cmd = Brain.Cmd(c, sql, args.ToArray()))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
                scoped.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetDouble(5)));
        }

        if (scoped.Count == 0)
        {
            return new ScopedSearchResult(resolvedPid, string.IsNullOrWhiteSpace(epochTag) ? null : epochTag, true,
                $"Low confidence: no threads matched strict scope project='{resolvedPid}'{(epochTag != "" ? $", epoch='{epochTag}'" : "")}. Refusing to fall back to unrelated projects.",
                new());
        }

        var terms = Regex.Split(query.ToLowerInvariant(), @"[^a-z0-9_]+").Where(t => t.Length >= 2).Distinct().ToList();
        var hits = new List<ScopedHit>();

        foreach (var s in scoped)
        {
            var chat = brain.Get(s.Id);
            if (chat == null) continue;
            var msgs = brain.Messages(s.Id);
            if (msgs.Count == 0 && chat.Title == Brain.HiddenTitle) continue;
            var sbText = new StringBuilder(chat.Title).Append('\n');
            foreach (var m in msgs.Take(40))
            {
                if (m.Text == Sections.Locked) continue;
                sbText.AppendLine(m.Text);
            }
            var full = Scrubber.Clean(sbText.ToString());
            var lower = full.ToLowerInvariant();
            int matches = terms.Count == 0 ? 1 : terms.Count(t => lower.Contains(t));
            if (terms.Count > 0 && matches == 0) continue;

            double score = (terms.Count == 0 ? 0.5 : (double)matches / terms.Count) * (s.Kind == "execution" ? 1.25 : 1.0);
            var evIds = new List<string>();
            using (var fq = Brain.Cmd(c, "SELECT footprint_id FROM execution_footprints WHERE thread_id=$t LIMIT 5", ("$t", s.Id)))
            using (var fr = fq.ExecuteReader())
                while (fr.Read()) evIds.Add(fr.GetString(0));

            hits.Add(new ScopedHit(s.Id, Scrubber.Clean(chat.Title), resolvedPid, s.Comp, s.Ep, s.Kind, s.Conf, Math.Round(score, 3), Brain.First(full, 220), evIds));
        }

        hits = hits.OrderByDescending(h => h.Score).Take(Math.Clamp(limit, 1, 50)).ToList();
        if (hits.Count == 0)
        {
            return new ScopedSearchResult(resolvedPid, string.IsNullOrWhiteSpace(epochTag) ? null : epochTag, true,
                $"Low confidence: 0 keyword matches inside strict scope project='{resolvedPid}'. Refusing to inject unrelated projects.",
                new());
        }

        return new ScopedSearchResult(resolvedPid, string.IsNullOrWhiteSpace(epochTag) ? null : epochTag, false, "", hits);
    }

    // ---- 4.1 Project suggestions (Accept / Reject; changes nothing before user accepts) ----
    public record Suggestion(string Id, string Kind, string Title, string Detail, string SourceIds, string TargetId, string Status);

    public static List<Suggestion> ListSuggestions(Brain brain, string status = "pending")
    {
        using var c = brain.Open();
        Init(c);
        using var q = Brain.Cmd(c, "SELECT id,kind,title,detail,source_ids,target_id,status FROM project_suggestions WHERE status=$s ORDER BY created_at DESC LIMIT 20", ("$s", status));
        using var r = q.ExecuteReader();
        var l = new List<Suggestion>();
        while (r.Read()) l.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6)));
        return l;
    }

    public static int GenerateSuggestions(Brain brain)
    {
        using var c = brain.Open();
        Init(c);
        var projs = brain.Projects().Where(p => p.Name != Brain.Unsorted && !Topics.Is(p.Name)).ToList();
        var rules = brain.Rules();
        var codeProjs = ProjectScanner.ListProjects(brain);
        int added = 0;
        var now = Brain.D(DateTime.UtcNow);

        void Propose(string kind, string title, string detail, string src, string tgt)
        {
            var id = DeterministicId("sug", $"{kind}|{src}|{tgt}");
            using var chk = Brain.Cmd(c, "SELECT 1 FROM project_suggestions WHERE id=$i", ("$i", id));
            if (chk.ExecuteScalar() != null) return;
            Brain.Exec(c, "INSERT INTO project_suggestions(id,kind,title,detail,source_ids,target_id,status,created_at) VALUES($i,$k,$t,$d,$s,$g,'pending',$a)",
                ("$i", id), ("$k", kind), ("$t", title), ("$d", detail), ("$s", src), ("$g", tgt), ("$a", now));
            added++;
        }

        // 1. Suggest merging projects that share a codebase folder or git remote
        var byRoot = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in projs)
        {
            var cp = CodeMap.ResolveProject(brain, p.Name);
            if (cp != null && !string.IsNullOrWhiteSpace(cp.Root))
            {
                if (!byRoot.TryGetValue(cp.Root, out var list)) byRoot[cp.Root] = list = new();
                list.Add(p.Name);
            }
        }
        foreach (var kv in byRoot.Where(kv => kv.Value.Count > 1))
        {
            var target = kv.Value[0];
            foreach (var other in kv.Value.Skip(1))
                Propose("merge", $"Merge '{other}' into '{target}'", $"Both point to codebase folder {Scrubber.Clean(kv.Key)}", other, target);
        }

        // 2. Suggest merging near-duplicate project names (e.g. renamed or hyphen/space variants)
        static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]", "");
        var byNorm = projs.GroupBy(p => Norm(p.Name)).Where(g => g.Key.Length >= 4 && g.Count() > 1);
        foreach (var g in byNorm)
        {
            var ordered = g.OrderByDescending(x => x.Chats).ToList();
            for (int i = 1; i < ordered.Count; i++)
                Propose("merge", $"Merge '{ordered[i].Name}' into '{ordered[0].Name}'", "Same normalized name across chats", ordered[i].Name, ordered[0].Name);
        }

        // 3. Suggest moving Unsorted chats whose working folder matches a known project
        var unsorted = brain.List("c.project=$u AND c.fixed=0 AND c.cwd<>''", 60, ("$u", Brain.Unsorted));
        foreach (var ch in unsorted)
        {
            foreach (var cp in codeProjs)
            {
                if (ch.Cwd.StartsWith(cp.Root, StringComparison.OrdinalIgnoreCase) && projs.Any(p => p.Name.Equals(cp.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    Propose("move", $"Move '{Brain.First(ch.Title, 40)}' to '{cp.Name}'", $"Chat folder matches {cp.Name}", ch.Id, cp.Name);
                    break;
                }
            }
        }

        return added;
    }

    public static string RespondSuggestion(Brain brain, string id, bool accept)
    {
        using var c = brain.Open();
        Init(c);
        using var q = Brain.Cmd(c, "SELECT kind,source_ids,target_id FROM project_suggestions WHERE id=$i AND status='pending'", ("$i", id));
        using var r = q.ExecuteReader();
        if (!r.Read()) return "Suggestion not found.";
        var kind = r.GetString(0);
        var src = r.GetString(1);
        var tgt = r.GetString(2);

        if (!accept)
        {
            Brain.Exec(c, "UPDATE project_suggestions SET status='rejected' WHERE id=$i", ("$i", id));
            return "Rejected.";
        }

        if (kind == "merge" && src != "" && tgt != "")
        {
            brain.JoinProject(src, tgt);
        }
        else if (kind == "move" && src != "" && tgt != "")
        {
            brain.MoveChat(src, tgt);
            SetThreadMetadata(c, src, tgt, "", "", "", "execution", 1.0, lockScope: true);
        }
        Brain.Exec(c, "UPDATE project_suggestions SET status='accepted' WHERE id=$i", ("$i", id));
        return $"Accepted ({kind}).";
    }

    /// <summary>5.4 & 5.5: Returns project decisions, open tasks, and flags notes whose referenced files/symbols no longer exist.</summary>
    public static string GetDecisionsAndTasks(Brain brain, string project)
    {
        var notes = brain.List("c.project=$p AND c.source='Notes' AND c.member=''", 20, ("$p", project));
        var fps = ExecutionMap.Query(brain, project, limit: 30).Where(f => f.Status == "applied").ToList();
        var cp = CodeMap.ResolveProject(brain, project);
        var knownFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (cp != null)
        {
            using var db = brain.Open();
            using var q = Brain.Cmd(db, "SELECT path FROM code_files WHERE project_root=$r", ("$r", cp.Root));
            using var r = q.ExecuteReader();
            while (r.Read()) knownFiles.Add(Path.GetFileName(r.GetString(0)));
        }

        var sb = new StringBuilder($"# Decisions & Open Tasks: {project}\n");
        if (notes.Count > 0)
        {
            sb.AppendLine("\n## Decisions & Notes");
            foreach (var n in notes)
            {
                var text = n.Summary != "" ? n.Summary : n.Title;
                bool outdated = false;
                if (knownFiles.Count > 0)
                    foreach (Match m in Regex.Matches(text, @"\b[\w-]+\.(?:cs|py|ts|tsx|js|xaml|cpp|h|inl)\b", RegexOptions.IgnoreCase))
                        if (!knownFiles.Contains(m.Value)) { outdated = true; break; }
                sb.AppendLine($"- [{n.Updated:yyyy-MM-dd}]{(outdated ? " [outdated?]" : "")} {Scrubber.Clean(Brain.First(text, 180))}");
            }
        }
        var facts = KnowledgeGraph.QueryFacts(brain, project, limit: 15);
        if (facts.Count > 0)
        {
            sb.AppendLine("\n## Active Facts");
            foreach (var f in facts) sb.AppendLine($"- [{f.ValidFrom}] {Scrubber.Clean(f.FactText)}");
        }
        if (fps.Count > 0)
        {
            sb.AppendLine("\n## Completed in Code");
            foreach (var fp in fps.Take(8)) sb.AppendLine($"- [{fp.Timestamp}] {Scrubber.Clean(Brain.First(fp.DiffSummary != "" ? fp.DiffSummary : fp.ToolActionSummary, 140))}");
        }
        return sb.ToString();
    }
}
