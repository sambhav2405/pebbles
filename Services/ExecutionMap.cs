using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Pebbles.Services;

public record ExecutionFootprint(
    string FootprintId,
    string ThreadId,
    string TurnId,
    string ProjectId,
    string ComponentId,
    string LineageId,
    string EpochTag,
    string RepoRoot,
    string GitBranch,
    string GitCommitSha,
    string DiffId,
    string DiffSummary,
    string McpToolName,
    string ToolActionSummary,
    string TouchedFilesJson,
    string Status,
    string Timestamp,
    string AuthorId);

public record TruthResolution(string WinnerSource, string EvidenceLabel, string Summary, List<string> EvidenceIds);

/// <summary>
/// Phase 2: Append-Only Execution Footprint Map ("Code Over Chat" Truth Engine).
/// </summary>
public static class ExecutionMap
{
    public const string SchemaSql = @"
CREATE TABLE IF NOT EXISTS execution_footprints(
    footprint_id TEXT PRIMARY KEY,
    thread_id TEXT NOT NULL DEFAULT '',
    turn_id TEXT NOT NULL DEFAULT '',
    project_id TEXT NOT NULL DEFAULT '',
    component_id TEXT NOT NULL DEFAULT '',
    lineage_id TEXT NOT NULL DEFAULT '',
    epoch_tag TEXT NOT NULL DEFAULT '',
    repo_root TEXT NOT NULL DEFAULT '',
    git_branch TEXT NOT NULL DEFAULT '',
    git_commit_sha TEXT NOT NULL DEFAULT '',
    diff_id TEXT NOT NULL DEFAULT '',
    diff_summary TEXT NOT NULL DEFAULT '',
    mcp_tool_name TEXT NOT NULL DEFAULT '',
    tool_action_summary TEXT NOT NULL DEFAULT '',
    touched_files_json TEXT NOT NULL DEFAULT '[]',
    status TEXT NOT NULL DEFAULT 'applied',
    timestamp TEXT NOT NULL,
    author_id TEXT NOT NULL DEFAULT 'local'
);
CREATE INDEX IF NOT EXISTS ef_proj_idx ON execution_footprints(project_id, epoch_tag, status, timestamp DESC);
CREATE INDEX IF NOT EXISTS ef_thread_idx ON execution_footprints(thread_id);";

    public static void Init(SqliteConnection c) => Brain.Exec(c, SchemaSql);

    public static ExecutionFootprint RecordFootprint(
        Brain brain,
        string threadId,
        string projectId,
        string componentId = "",
        string lineageId = "",
        string epochTag = "",
        string repoRoot = "",
        string gitBranch = "",
        string gitCommitSha = "",
        string diffSummary = "",
        string mcpToolName = "",
        string toolActionSummary = "",
        IEnumerable<string>? touchedFiles = null,
        string status = "applied",
        string authorId = "local",
        string? timestamp = null,
        string turnId = "")
    {
        using var c = brain.Open();
        Init(c);
        var ts = string.IsNullOrWhiteSpace(timestamp) ? Brain.D(DateTime.UtcNow) : timestamp.Trim();
        var filesJson = JsonSerializer.Serialize((touchedFiles ?? Array.Empty<string>()).Select(Scrubber.ForShare).ToArray());
        var cleanDiff = Scrubber.ForShare(diffSummary);
        var cleanTool = Scrubber.ForShare(toolActionSummary);
        var fid = ProjectHierarchy.DeterministicId("fp", $"{projectId}|{threadId}|{gitCommitSha}|{mcpToolName}|{ts}|{cleanDiff}");

        Brain.Exec(c,
            @"INSERT OR IGNORE INTO execution_footprints
              (footprint_id,thread_id,turn_id,project_id,component_id,lineage_id,epoch_tag,repo_root,git_branch,git_commit_sha,diff_id,diff_summary,mcp_tool_name,tool_action_summary,touched_files_json,status,timestamp,author_id)
              VALUES($id,$th,$tu,$p,$c,$l,$e,$rr,$br,$sha,$did,$ds,$mt,$tsum,$tf,$st,$ts,$au)",
            ("$id", fid), ("$th", threadId), ("$tu", turnId), ("$p", projectId), ("$c", componentId), ("$l", lineageId), ("$e", epochTag),
            ("$rr", Scrubber.ForShare(repoRoot)), ("$br", gitBranch), ("$sha", gitCommitSha), ("$did", gitCommitSha),
            ("$ds", cleanDiff), ("$mt", mcpToolName), ("$tsum", cleanTool), ("$tf", filesJson), ("$st", status), ("$ts", ts), ("$au", authorId));

        return new ExecutionFootprint(fid, threadId, turnId, projectId, componentId, lineageId, epochTag, repoRoot, gitBranch, gitCommitSha, gitCommitSha, cleanDiff, mcpToolName, cleanTool, filesJson, status, ts, authorId);
    }

    public static int ScanGitRepo(Brain brain, string repoRoot, string projectId, string componentId = "", string epochTag = "", int maxCommits = 30)
    {
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(Path.Combine(repoRoot, ".git"))) return 0;
        var psi = new ProcessStartInfo("git", $"log -n {Math.Clamp(maxCommits, 1, 200)} --name-only --pretty=format:===%H|%ai|%s")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var p = Process.Start(psi);
        if (p == null) return 0;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit(10_000);

        int count = 0;
        string sha = "", ts = "", subj = "";
        var files = new List<string>();
        void Flush()
        {
            if (sha == "") return;
            RecordFootprint(brain, threadId: "", projectId: projectId, componentId: componentId, epochTag: epochTag,
                repoRoot: repoRoot, gitCommitSha: sha, diffSummary: subj, touchedFiles: files, status: "applied", timestamp: ts);
            count++;
        }

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("==="))
            {
                Flush();
                files.Clear();
                var parts = line[3..].Split('|', 3);
                sha = parts.ElementAtOrDefault(0) ?? "";
                ts = parts.ElementAtOrDefault(1) ?? "";
                subj = parts.ElementAtOrDefault(2) ?? "";
            }
            else if (line != "")
            {
                files.Add(line);
            }
        }
        Flush();
        return count;
    }

    public static List<ExecutionFootprint> Query(Brain brain, string projectId, string filePath = "", string commitSha = "", string featureQuery = "", string epochTag = "", int limit = 30)
    {
        using var c = brain.Open();
        Init(c);
        var where = new List<string> { "lower(project_id)=lower($p)" };
        var args = new List<(string, object?)> { ("$p", projectId.Trim()) };
        if (!string.IsNullOrWhiteSpace(epochTag)) { where.Add("epoch_tag=$ep"); args.Add(("$ep", epochTag.Trim())); }
        if (!string.IsNullOrWhiteSpace(commitSha)) { where.Add("git_commit_sha LIKE $sha"); args.Add(("$sha", commitSha.Trim() + "%")); }
        if (!string.IsNullOrWhiteSpace(filePath)) { where.Add("touched_files_json LIKE $fp"); args.Add(("$fp", "%" + filePath.Trim() + "%")); }
        if (!string.IsNullOrWhiteSpace(featureQuery)) { where.Add("(diff_summary LIKE $fq OR tool_action_summary LIKE $fq OR touched_files_json LIKE $fq)"); args.Add(("$fq", "%" + featureQuery.Trim() + "%")); }

        var sql = $"SELECT footprint_id,thread_id,turn_id,project_id,component_id,lineage_id,epoch_tag,repo_root,git_branch,git_commit_sha,diff_id,diff_summary,mcp_tool_name,tool_action_summary,touched_files_json,status,timestamp,author_id FROM execution_footprints WHERE {string.Join(" AND ", where)} ORDER BY timestamp DESC LIMIT {Math.Clamp(limit, 1, 200)}";
        using var cmd = Brain.Cmd(c, sql, args.ToArray());
        using var r = cmd.ExecuteReader();
        var list = new List<ExecutionFootprint>();
        while (r.Read())
        {
            list.Add(new ExecutionFootprint(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
                r.GetString(7), r.GetString(8), r.GetString(9), r.GetString(10), r.GetString(11), r.GetString(12), r.GetString(13),
                r.GetString(14), r.GetString(15), r.GetString(16), r.GetString(17)));
        }
        return list;
    }

    /// <summary>
    /// Deterministic Truth Precedence:
    /// 1. Latest applied code/footprint on active branch or selected epoch
    /// 2. Locked user override / user_profile
    /// 3. Bi-temporal valid_to IS NULL facts corroborated by footprints
    /// 4. design_spec / discussion_only ("discussed, not confirmed in code")
    /// </summary>
    public static TruthResolution ResolveTruth(Brain brain, string projectId, string topicQuery, string epochTag = "")
    {
        var fps = Query(brain, projectId, featureQuery: topicQuery, epochTag: epochTag, limit: 10)
            .Where(f => f.Status == "applied").ToList();
        if (fps.Count > 0)
        {
            var latest = fps[0];
            var desc = string.IsNullOrEmpty(latest.DiffSummary) ? latest.ToolActionSummary : latest.DiffSummary;
            return new TruthResolution("applied_footprint", "code_verified",
                $"Code-verified state ({latest.Timestamp}): {desc} [files: {latest.TouchedFilesJson}]",
                fps.Select(x => x.FootprintId).ToList());
        }

        var facts = KnowledgeGraph.QueryFacts(brain, projectId, topicQuery, limit: 5);
        if (facts.Count > 0)
        {
            return new TruthResolution("bi_temporal_fact", "fact_active",
                $"Active knowledge fact ({facts[0].ValidFrom}): {facts[0].FactText}",
                facts.Select(x => x.Id).ToList());
        }

        return new TruthResolution("discussion_only", "discussed, not confirmed in code",
            $"No applied execution footprint or active fact found for '{topicQuery}' in project '{projectId}' (discussed, not confirmed in code).",
            new());
    }
}
