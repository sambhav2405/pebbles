using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Pebbles.Services;

public record BundleExportResult(string BundleId, string BundlePath, string ProjectId, string? EpochTag, string Mode, int FactCount, int FootprintCount, int ThreadCount, bool Encrypted);
public record BundleImportResult(string BundleId, string ProjectId, string Mode, string AuthorId, int FactsImported, int FootprintsImported, int ThreadsImported);

/// <summary>
/// Phase 3: Selective, Secret-Scrubbed, Compressed & AES-256-GCM Encrypted Project/Epoch Bundles (.pebbles-pack).
/// </summary>
public static class BundleSync
{
    private static readonly byte[] MagicEnc = Encoding.ASCII.GetBytes("PBLPACK1"); // AES-256-GCM
    private static readonly byte[] MagicPlain = Encoding.ASCII.GetBytes("PBLPACK0"); // GZip JSON

    public const string SchemaSql = @"
CREATE TABLE IF NOT EXISTS bundle_imports(
    bundle_id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL,
    epoch_tag TEXT NOT NULL DEFAULT '',
    author_id TEXT NOT NULL,
    mode TEXT NOT NULL,
    imported_at TEXT NOT NULL,
    manifest_json TEXT NOT NULL
);";

    public static void Init(SqliteConnection c) => Brain.Exec(c, SchemaSql);

    public static BundleExportResult ExportProjectBundle(
        Brain brain,
        string projectIdOrName,
        string? epochTag,
        string mode,
        string outputPath,
        string? passphrase = null)
    {
        mode = string.Equals(mode, "full", StringComparison.OrdinalIgnoreCase) ? "full" : "ledger";
        using var c = brain.Open();
        ProjectHierarchy.Init(c);
        ExecutionMap.Init(c);
        KnowledgeGraph.Init(c);
        Init(c);

        var (proj, _) = ProjectHierarchy.ResolveFolderOrAlias(brain, projectIdOrName);
        var pid = proj.ProjectId;
        var ep = string.IsNullOrWhiteSpace(epochTag) ? null : epochTag.Trim();
        var bundleId = ProjectHierarchy.DeterministicId("bnd", $"{pid}|{ep}|{mode}|{DateTime.UtcNow:yyyyMMddHHmmss}");

        // 1. Components & Epochs for this project ONLY
        var components = new List<ComponentNode>();
        using (var cq = Brain.Cmd(c, "SELECT component_id,project_id,display_name,folder_path,git_remote_url,platform,merged_into_component_id,is_user_locked FROM project_components WHERE project_id=$p", ("$p", pid)))
        using (var cr = cq.ExecuteReader())
            while (cr.Read())
                components.Add(new ComponentNode(cr.GetString(0), cr.GetString(1), cr.GetString(2), Scrubber.ForShare(cr.GetString(3)), Scrubber.ForShare(cr.GetString(4)), cr.GetString(5), cr.IsDBNull(6) ? null : cr.GetString(6), cr.GetInt64(7) != 0));

        var epochs = new List<EpochNode>();
        using (var eq = Brain.Cmd(c, "SELECT epoch_id,lineage_id,project_id,epoch_tag,start_at,end_at,description,is_default_active FROM project_epochs WHERE project_id=$p" + (ep != null ? " AND epoch_tag=$e" : ""), ("$p", pid), ("$e", ep ?? "")))
        using (var er = eq.ExecuteReader())
            while (er.Read())
                epochs.Add(new EpochNode(er.GetString(0), er.GetString(1), er.GetString(2), er.GetString(3), er.GetString(4), er.GetString(5), Scrubber.ForShare(er.GetString(6)), er.GetInt64(7) != 0));

        // 2. Bi-temporal facts for this project ONLY (excluding personal)
        var facts = KnowledgeGraph.QueryFacts(brain, proj.CanonicalName, limit: 200)
            .Concat(KnowledgeGraph.QueryFacts(brain, pid, limit: 200))
            .GroupBy(f => f.Id).Select(g => g.First())
            .Where(f => f.Section != Sections.Personal)
            .Select(f => f with { FactText = Scrubber.ForShare(f.FactText), Provenance5We = Scrubber.ForShare(f.Provenance5We) })
            .ToList();

        // 3. Execution footprints for this project (+ epoch filter if specified)
        var footprints = ExecutionMap.Query(brain, pid, epochTag: ep ?? "", limit: 200)
            .Select(fp => fp with { DiffSummary = Scrubber.ForShare(fp.DiffSummary), ToolActionSummary = Scrubber.ForShare(fp.ToolActionSummary), TouchedFilesJson = Scrubber.ForShare(fp.TouchedFilesJson) })
            .ToList();

        // 4. Threads (only in "full" mode, strictly scoped to project + epoch, never personal)
        var threads = new List<object>();
        if (mode == "full")
        {
            var sql = "SELECT c.id, c.title, c.updated, tm.component_id, tm.epoch_tag, tm.thread_kind FROM thread_metadata tm JOIN chats c ON c.id=tm.thread_id WHERE tm.project_id=$p"
                + (ep != null ? " AND tm.epoch_tag=$e" : "");
            using var tq = Brain.Cmd(c, sql, ("$p", pid), ("$e", ep ?? ""));
            using var tr = tq.ExecuteReader();
            while (tr.Read())
            {
                var tid = tr.GetString(0);
                if (Sections.Mostly(brain, tid) == Sections.Personal) continue;
                var msgs = new List<object>();
                using var mq = Brain.Cmd(c, "SELECT role, ts, text FROM msgs WHERE chat=$id AND text<>$l ORDER BY id LIMIT 100", ("$id", tid), ("$l", Sections.Locked));
                using var mr = mq.ExecuteReader();
                while (mr.Read())
                    msgs.Add(new { role = mr.GetString(0), ts = mr.GetString(1), text = Scrubber.ForShare(mr.GetString(2)) });

                threads.Add(new
                {
                    id = tid,
                    title = Scrubber.ForShare(tr.GetString(1)),
                    updated = tr.GetString(2),
                    component_id = tr.GetString(3),
                    epoch_tag = tr.GetString(4),
                    thread_kind = tr.GetString(5),
                    messages = msgs
                });
            }
        }

        var payload = new
        {
            bundle_id = bundleId,
            mode,
            exported_at = Brain.D(DateTime.UtcNow),
            project = proj,
            epoch_tag = ep ?? "",
            components,
            epochs,
            facts,
            footprints,
            threads
        };

        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = false }));
        byte[] gzBytes;
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                gz.Write(jsonBytes, 0, jsonBytes.Length);
            gzBytes = ms.ToArray();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        bool encrypted = !string.IsNullOrEmpty(passphrase);
        if (encrypted)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase!), salt, 100_000, HashAlgorithmName.SHA256, 32);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[gzBytes.Length];
            var tag = new byte[16];
            using (var aes = new AesGcm(key, 16))
                aes.Encrypt(nonce, gzBytes, cipher, tag);

            using var fs = File.Create(outputPath);
            fs.Write(MagicEnc);
            fs.Write(salt);
            fs.Write(nonce);
            fs.Write(tag);
            fs.Write(cipher);
        }
        else
        {
            using var fs = File.Create(outputPath);
            fs.Write(MagicPlain);
            fs.Write(gzBytes);
        }

        return new BundleExportResult(bundleId, outputPath, pid, ep, mode, facts.Count, footprints.Count, threads.Count, encrypted);
    }

    public static BundleImportResult ImportProjectBundle(
        Brain brain,
        string bundlePath,
        string mode = "merge",
        string? passphrase = null,
        string authorId = "teammate")
    {
        var raw = File.ReadAllBytes(bundlePath);
        if (raw.Length < 8) throw new InvalidDataException("Invalid .pebbles-pack bundle.");
        var magic = raw.AsSpan(0, 8);
        byte[] gzBytes;
        if (magic.SequenceEqual(MagicEnc))
        {
            if (string.IsNullOrEmpty(passphrase)) throw new InvalidOperationException("Passphrase required for encrypted .pebbles-pack.");
            var salt = raw.AsSpan(8, 16);
            var nonce = raw.AsSpan(24, 12);
            var tag = raw.AsSpan(36, 16);
            var cipher = raw.AsSpan(52);
            var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, 100_000, HashAlgorithmName.SHA256, 32);
            gzBytes = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, gzBytes);
        }
        else if (magic.SequenceEqual(MagicPlain))
        {
            gzBytes = raw[8..];
        }
        else
        {
            throw new InvalidDataException("Unrecognized .pebbles-pack header.");
        }

        string json;
        using (var ms = new MemoryStream(gzBytes))
        using (var gz = new GZipStream(ms, CompressionMode.Decompress))
        using (var sr = new StreamReader(gz, Encoding.UTF8))
            json = sr.ReadToEnd();

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var bundleId = root.GetProperty("bundle_id").GetString() ?? Guid.NewGuid().ToString("N")[..10];
        var projEl = root.GetProperty("project");
        var pid = projEl.GetProperty("ProjectId").GetString() ?? "";
        var pname = projEl.GetProperty("CanonicalName").GetString() ?? "ImportedProject";
        var lineage = projEl.GetProperty("LineageId").GetString() ?? "";
        var ep = root.GetProperty("epoch_tag").GetString() ?? "";

        using var c = brain.Open();
        ProjectHierarchy.Init(c);
        ExecutionMap.Init(c);
        KnowledgeGraph.Init(c);
        Init(c);

        if (mode != "isolated_read")
            ProjectHierarchy.EnsureProject(c, pname, lineage);

        int factCount = 0, fpCount = 0, threadCount = 0;

        if (root.TryGetProperty("facts", out var factsEl))
        {
            foreach (var f in factsEl.EnumerateArray())
            {
                var ft = f.GetProperty("FactText").GetString() ?? "";
                if (ft == "") continue;
                var id = $"{bundleId}_{f.GetProperty("Id").GetString()}";
                Brain.Exec(c,
                    "INSERT OR IGNORE INTO kg_facts(id,project,section,subject,predicate,object,fact_text,valid_from,valid_to,recorded_at,invalidated_at,session_id,provenance_5we) VALUES($id,$p,$s,$su,$pr,$ob,$ft,$vf,NULL,$ra,NULL,$sid,$prov)",
                    ("$id", id), ("$p", pid), ("$s", f.GetProperty("Section").GetString() ?? "technical"),
                    ("$su", f.GetProperty("Subject").GetString() ?? ""), ("$pr", f.GetProperty("Predicate").GetString() ?? ""),
                    ("$ob", f.GetProperty("Object").GetString() ?? ""), ("$ft", ft),
                    ("$vf", f.GetProperty("ValidFrom").GetString() ?? Brain.D(DateTime.UtcNow)),
                    ("$ra", Brain.D(DateTime.UtcNow)), ("$sid", $"bundle:{bundleId}"),
                    ("$prov", $"author={authorId};bundle={bundleId}"));
                factCount++;
            }
        }

        if (root.TryGetProperty("footprints", out var fpsEl))
        {
            foreach (var fp in fpsEl.EnumerateArray())
            {
                ExecutionMap.RecordFootprint(brain,
                    threadId: fp.GetProperty("ThreadId").GetString() ?? "",
                    projectId: pid,
                    componentId: fp.GetProperty("ComponentId").GetString() ?? "",
                    lineageId: lineage,
                    epochTag: fp.GetProperty("EpochTag").GetString() ?? ep,
                    repoRoot: fp.GetProperty("RepoRoot").GetString() ?? "",
                    gitCommitSha: fp.GetProperty("GitCommitSha").GetString() ?? "",
                    diffSummary: fp.GetProperty("DiffSummary").GetString() ?? "",
                    mcpToolName: fp.GetProperty("McpToolName").GetString() ?? "",
                    toolActionSummary: fp.GetProperty("ToolActionSummary").GetString() ?? "",
                    status: fp.GetProperty("Status").GetString() ?? "applied",
                    authorId: $"{authorId}@{bundleId}",
                    timestamp: fp.GetProperty("Timestamp").GetString());
                fpCount++;
            }
        }

        if (root.TryGetProperty("threads", out var thEl))
        {
            foreach (var th in thEl.EnumerateArray())
            {
                var origId = th.GetProperty("id").GetString() ?? "";
                var newTid = mode == "isolated_read" ? $"{bundleId}_{origId}" : origId;
                var title = th.GetProperty("title").GetString() ?? "";
                var updated = th.GetProperty("updated").GetString() ?? Brain.D(DateTime.UtcNow);
                Brain.Exec(c,
                    "INSERT OR IGNORE INTO chats(id,source,session,title,project,started,updated,n,member,summary) VALUES($id,'Bundle',$b,$t,$p,$u,$u,1,$au,$t)",
                    ("$id", newTid), ("$b", bundleId), ("$t", title), ("$p", pname), ("$u", updated), ("$au", authorId));
                ProjectHierarchy.SetThreadMetadata(c, newTid, pid,
                    th.GetProperty("component_id").GetString() ?? "",
                    lineage,
                    th.GetProperty("epoch_tag").GetString() ?? ep,
                    th.GetProperty("thread_kind").GetString() ?? "unknown",
                    0.95, lockScope: true);
                if (th.TryGetProperty("messages", out var msgsEl))
                {
                    int idx = 0;
                    foreach (var m in msgsEl.EnumerateArray())
                    {
                        idx++;
                        Brain.Exec(c, "INSERT OR IGNORE INTO msgs(chat,role,ts,text,k) VALUES($c,$r,$ts,$tx,$k)",
                            ("$c", newTid), ("$r", m.GetProperty("role").GetString() ?? "user"),
                            ("$ts", m.GetProperty("ts").GetString() ?? updated),
                            ("$tx", m.GetProperty("text").GetString() ?? ""),
                            ("$k", $"{bundleId}:{newTid}:{idx}"));
                    }
                }
                threadCount++;
            }
        }

        Brain.Exec(c,
            "INSERT OR REPLACE INTO bundle_imports(bundle_id,project_id,epoch_tag,author_id,mode,imported_at,manifest_json) VALUES($b,$p,$e,$a,$m,$t,$mj)",
            ("$b", bundleId), ("$p", pid), ("$e", ep), ("$a", authorId), ("$m", mode), ("$t", Brain.D(DateTime.UtcNow)),
            ("$mj", JsonSerializer.Serialize(new { factCount, fpCount, threadCount })));

        return new BundleImportResult(bundleId, pid, mode, authorId, factCount, fpCount, threadCount);
    }
}
