using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Pebbles.Models;

namespace Pebbles.Services;

public enum ConflictVerdict { NOOP, SUPERSEDE, REFINE, COEXIST }

public record ConflictResolutionResult(
    ConflictVerdict Verdict,
    string FactId,
    string? SupersededFactId,
    int ShortlistedCandidates,
    long? AuditId,
    string Message);

/// <summary>
/// Bi-Temporal Knowledge Graph, Core/Working Memory, Two-Stage Conflict Resolution,
/// SHA-256 Embedding Cache, and Audit/Rollback Log for Pebbles.
/// </summary>
public static class KnowledgeGraph
{
    public const string SchemaSql = @"
CREATE TABLE IF NOT EXISTS kg_facts(
    id TEXT PRIMARY KEY,
    project TEXT NOT NULL DEFAULT '',
    section TEXT NOT NULL DEFAULT 'technical',
    subject TEXT NOT NULL DEFAULT '',
    predicate TEXT NOT NULL DEFAULT '',
    object TEXT NOT NULL DEFAULT '',
    fact_text TEXT NOT NULL,
    valid_from TEXT NOT NULL,
    valid_to TEXT NULL,
    recorded_at TEXT NOT NULL,
    invalidated_at TEXT NULL,
    session_id TEXT NOT NULL DEFAULT '',
    provenance_5we TEXT NOT NULL DEFAULT '',
    embedding BLOB NULL
);
CREATE INDEX IF NOT EXISTS kg_active_idx ON kg_facts(project, predicate, valid_to) WHERE valid_to IS NULL;
CREATE INDEX IF NOT EXISTS kg_temporal_idx ON kg_facts(project, valid_from, valid_to);

CREATE TABLE IF NOT EXISTS core_memory(
    block_key TEXT PRIMARY KEY,
    project TEXT NOT NULL DEFAULT '',
    section TEXT NOT NULL DEFAULT 'technical',
    content TEXT NOT NULL DEFAULT '',
    max_chars INTEGER NOT NULL DEFAULT 2000,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS memory_audit(
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    ts TEXT NOT NULL,
    actor TEXT NOT NULL,
    op TEXT NOT NULL,
    target_table TEXT NOT NULL,
    target_id TEXT NOT NULL,
    before_json TEXT NOT NULL DEFAULT '',
    after_json TEXT NOT NULL DEFAULT '',
    rolled_back INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS memory_audit_ts ON memory_audit(ts DESC);

CREATE TABLE IF NOT EXISTS embed_cache(
    sha TEXT PRIMARY KEY,
    model TEXT NOT NULL DEFAULT 'bge-small',
    v BLOB NOT NULL,
    created_at TEXT NOT NULL
) WITHOUT ROWID;";

    public static void Init(SqliteConnection c) => Brain.Exec(c, SchemaSql);

    public static string Sha256Hex(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static byte[] Quantize(float[] v)
    {
        var b = new byte[v.Length];
        for (int i = 0; i < v.Length; i++)
            b[i] = (byte)(sbyte)Math.Clamp(MathF.Round(v[i] * 400f), -127, 127);
        return b;
    }

    public static float[] Dequantize(byte[] blob)
    {
        var s = MemoryMarshal.Cast<byte, sbyte>(blob);
        var f = new float[s.Length];
        for (int i = 0; i < s.Length; i++) f[i] = s[i] / 400f;
        return f;
    }

    public static byte[]? GetOrComputeEmbedding(Brain brain, SqliteConnection c, string text, bool isQuery = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var key = Sha256Hex((isQuery ? "q:" : "p:") + text.Trim());
        using (var q = Brain.Cmd(c, "SELECT v FROM embed_cache WHERE sha=$s", ("$s", key)))
        {
            if (q.ExecuteScalar() is byte[] cached && cached.Length > 0)
                return cached;
        }
        var vec = MeaningHost.VectorCached(text, isQuery);
        if (vec == null || vec.Length == 0) return null;
        var blob = Quantize(vec);
        Brain.Exec(c, "INSERT OR REPLACE INTO embed_cache(sha, model, v, created_at) VALUES($s, 'onnx', $v, $t)",
            ("$s", key), ("$v", blob), ("$t", Brain.D(DateTime.UtcNow)));
        return blob;
    }

    // ---- Core / Working Memory (Self-Editing Tier) ----
    public static List<CoreMemoryBlock> GetCoreMemory(Brain brain, string project = "")
    {
        using var c = brain.Open();
        Init(c);
        var sql = string.IsNullOrWhiteSpace(project)
            ? "SELECT block_key, project, section, content, max_chars, updated_at FROM core_memory ORDER BY updated_at DESC"
            : "SELECT block_key, project, section, content, max_chars, updated_at FROM core_memory WHERE lower(project)=lower($p) OR project='' ORDER BY updated_at DESC";
        using var q = Brain.Cmd(c, sql, ("$p", project.Trim()));
        using var r = q.ExecuteReader();
        var list = new List<CoreMemoryBlock>();
        while (r.Read())
        {
            var sec = r.GetString(2);
            if (brain.Parts != null && !brain.Parts.Contains(sec)) continue;
            list.Add(new CoreMemoryBlock(r.GetString(0), r.GetString(1), sec, r.GetString(3), r.GetInt32(4), r.GetString(5)));
        }
        return list;
    }

    public static (CoreMemoryBlock Block, long AuditId) ReplaceCoreMemory(
        Brain brain, string blockKey, string newContent, string project = "", string actor = "mcp", int maxChars = 2000)
    {
        blockKey = blockKey.Trim();
        if (string.IsNullOrEmpty(blockKey)) throw new ArgumentException("block_key is required.");
        maxChars = Math.Clamp(maxChars, 200, 8000);
        if (newContent.Length > maxChars)
            throw new InvalidOperationException($"Core memory block '{blockKey}' exceeds limit ({newContent.Length} > {maxChars} chars). Summarize or trim it.");

        var sec = Sections.Of(newContent, code: true);
        if (sec == Sections.Unsure) sec = Sections.Technical;
        if (brain.Parts != null && !brain.Parts.Contains(sec))
            throw new UnauthorizedAccessException($"Section '{sec}' is locked for this app.");

        using var c = brain.Open();
        Init(c);
        string beforeJson = "";
        using (var q = Brain.Cmd(c, "SELECT project, section, content, max_chars, updated_at FROM core_memory WHERE block_key=$k", ("$k", blockKey)))
        using (var r = q.ExecuteReader())
        {
            if (r.Read())
            {
                beforeJson = JsonSerializer.Serialize(new CoreMemoryBlock(blockKey, r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetString(4)));
            }
        }

        var now = Brain.D(DateTime.UtcNow);
        var block = new CoreMemoryBlock(blockKey, project.Trim(), sec, newContent, maxChars, now);
        using var t = c.BeginTransaction();
        using (var u = Brain.Cmd(c,
            "INSERT OR REPLACE INTO core_memory(block_key, project, section, content, max_chars, updated_at) VALUES($k,$p,$s,$c,$m,$u)",
            ("$k", block.BlockKey), ("$p", block.Project), ("$s", block.Section), ("$c", block.Content), ("$m", block.MaxChars), ("$u", block.UpdatedAt)))
        {
            u.Transaction = t;
            u.ExecuteNonQuery();
        }
        long auditId = WriteAudit(c, t, actor, "core_memory_replace", "core_memory", blockKey, beforeJson, JsonSerializer.Serialize(block));
        t.Commit();
        return (block, auditId);
    }

    // ---- Bi-Temporal Knowledge Graph + Two-Stage Conflict Resolution ----
    public static List<KgFact> QueryFacts(Brain brain, string project = "", string query = "", string asOf = "", int limit = 25)
    {
        using var c = brain.Open();
        Init(c);
        var where = new List<string>();
        var args = new List<(string, object?)>();

        if (!string.IsNullOrWhiteSpace(project))
        {
            where.Add("lower(project)=lower($p)");
            args.Add(("$p", project.Trim()));
        }
        if (string.IsNullOrWhiteSpace(asOf))
        {
            where.Add("valid_to IS NULL AND invalidated_at IS NULL");
        }
        else
        {
            where.Add("valid_from <= $asof AND (valid_to IS NULL OR valid_to > $asof) AND (invalidated_at IS NULL OR invalidated_at > $asof)");
            args.Add(("$asof", asOf.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(query))
        {
            where.Add("(fact_text LIKE $q OR subject LIKE $q OR predicate LIKE $q OR object LIKE $q)");
            args.Add(("$q", "%" + query.Trim() + "%"));
        }

        var sql = $"SELECT id,project,section,subject,predicate,object,fact_text,valid_from,valid_to,recorded_at,invalidated_at,session_id,provenance_5we FROM kg_facts"
            + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
            + $" ORDER BY recorded_at DESC LIMIT {Math.Clamp(limit, 1, 200)}";

        using var cmd = Brain.Cmd(c, sql, args.ToArray());
        using var r = cmd.ExecuteReader();
        var list = new List<KgFact>();
        while (r.Read())
        {
            var sec = r.GetString(2);
            if (brain.Parts != null && !brain.Parts.Contains(sec)) continue;
            list.Add(new KgFact(
                r.GetString(0), r.GetString(1), sec, r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
                r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
                r.GetString(11), r.GetString(12)));
        }
        return list;
    }

    public static ConflictResolutionResult UpsertFact(
        Brain brain,
        string project,
        string subject,
        string predicate,
        string obj,
        string factText,
        string? validFrom = null,
        string sessionId = "",
        string provenance5We = "",
        string actor = "mcp",
        string? forcedVerdict = null)
    {
        if (string.IsNullOrWhiteSpace(factText)) throw new ArgumentException("fact_text is required.");
        var sec = Sections.Of(factText, code: true);
        if (sec == Sections.Unsure) sec = Sections.Technical;
        if (brain.Parts != null && !brain.Parts.Contains(sec))
            throw new UnauthorizedAccessException($"Section '{sec}' is locked for this app.");

        var now = Brain.D(DateTime.UtcNow);
        var vf = string.IsNullOrWhiteSpace(validFrom) ? now : validFrom.Trim();
        project = project.Trim();
        subject = subject.Trim();
        predicate = predicate.Trim();
        obj = obj.Trim();
        factText = factText.Trim();

        using var c = brain.Open();
        Init(c);

        var newVecBlob = GetOrComputeEmbedding(brain, c, factText, isQuery: false);
        var newVec = newVecBlob != null ? Dequantize(newVecBlob) : null;

        // Stage 1: Two-Stage Conflict Filter (Predicate/Subject match + Cosine Similarity shortlist)
        var candidates = new List<(KgFact Fact, float Sim)>();
        using (var q = Brain.Cmd(c,
            "SELECT id,project,section,subject,predicate,object,fact_text,valid_from,valid_to,recorded_at,invalidated_at,session_id,provenance_5we,embedding FROM kg_facts WHERE valid_to IS NULL AND invalidated_at IS NULL AND lower(project)=lower($p)",
            ("$p", project)))
        using (var r = q.ExecuteReader())
        {
            while (r.Read())
            {
                var f = new KgFact(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
                    r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
                    r.GetString(11), r.GetString(12));

                bool predMatch = !string.IsNullOrEmpty(predicate) && f.Predicate.Equals(predicate, StringComparison.OrdinalIgnoreCase);
                bool subjMatch = !string.IsNullOrEmpty(subject) && f.Subject.Equals(subject, StringComparison.OrdinalIgnoreCase);
                float sim = 0f;
                if (newVec != null && !r.IsDBNull(13))
                {
                    var oldVec = Dequantize((byte[])r[13]);
                    if (oldVec.Length == newVec.Length)
                        sim = TensorPrimitives.CosineSimilarity(newVec, oldVec);
                }
                else if (f.FactText.Equals(factText, StringComparison.OrdinalIgnoreCase))
                {
                    sim = 1.0f;
                }

                if ((predMatch && subjMatch) || sim >= 0.68f)
                    candidates.Add((f, sim));
            }
        }

        candidates = candidates.OrderByDescending(x => x.Sim).Take(5).ToList();

        // Stage 2: Conflict Resolution Classification (NOOP / SUPERSEDE / REFINE / COEXIST)
        ConflictVerdict verdict = ConflictVerdict.COEXIST;
        KgFact? top = candidates.FirstOrDefault().Fact;

        if (!string.IsNullOrWhiteSpace(forcedVerdict) && Enum.TryParse<ConflictVerdict>(forcedVerdict, true, out var fv))
        {
            verdict = fv;
        }
        else if (top != null)
        {
            if (top.FactText.Equals(factText, StringComparison.OrdinalIgnoreCase) || candidates[0].Sim >= 0.94f)
                verdict = ConflictVerdict.NOOP;
            else if (!string.IsNullOrEmpty(subject) && !string.IsNullOrEmpty(predicate) &&
                     top.Subject.Equals(subject, StringComparison.OrdinalIgnoreCase) &&
                     top.Predicate.Equals(predicate, StringComparison.OrdinalIgnoreCase))
                verdict = top.Object.Equals(obj, StringComparison.OrdinalIgnoreCase) ? ConflictVerdict.REFINE : ConflictVerdict.SUPERSEDE;
            else if (candidates[0].Sim >= 0.80f)
                verdict = ConflictVerdict.REFINE;
        }

        if (verdict == ConflictVerdict.NOOP && top != null)
            return new ConflictResolutionResult(ConflictVerdict.NOOP, top.Id, null, candidates.Count, null, "Fact already exists (NOOP).");

        var newId = Guid.NewGuid().ToString("N")[..10];
        var newFact = new KgFact(newId, project, sec, subject, predicate, obj, factText, vf, null, now, null, sessionId, provenance5We);

        using var t = c.BeginTransaction();
        string? supersededId = null;
        if ((verdict == ConflictVerdict.SUPERSEDE || verdict == ConflictVerdict.REFINE) && top != null)
        {
            supersededId = top.Id;
            using var upd = Brain.Cmd(c, "UPDATE kg_facts SET valid_to=$vt, invalidated_at=$ia WHERE id=$id",
                ("$vt", vf), ("$ia", now), ("$id", top.Id));
            upd.Transaction = t;
            upd.ExecuteNonQuery();
            WriteAudit(c, t, actor, verdict == ConflictVerdict.SUPERSEDE ? "fact_supersede" : "fact_refine", "kg_facts", top.Id,
                JsonSerializer.Serialize(top), JsonSerializer.Serialize(top with { ValidTo = vf, InvalidatedAt = now }));
        }

        using (var ins = Brain.Cmd(c,
            "INSERT INTO kg_facts(id,project,section,subject,predicate,object,fact_text,valid_from,valid_to,recorded_at,invalidated_at,session_id,provenance_5we,embedding) VALUES($id,$p,$s,$su,$pr,$ob,$ft,$vf,NULL,$ra,NULL,$sid,$prov,$emb)",
            ("$id", newId), ("$p", project), ("$s", sec), ("$su", subject), ("$pr", predicate), ("$ob", obj),
            ("$ft", factText), ("$vf", vf), ("$ra", now), ("$sid", sessionId), ("$prov", provenance5We), ("$emb", (object?)newVecBlob ?? DBNull.Value)))
        {
            ins.Transaction = t;
            ins.ExecuteNonQuery();
        }
        long auditId = WriteAudit(c, t, actor, "fact_insert", "kg_facts", newId, "", JsonSerializer.Serialize(newFact));
        t.Commit();

        return new ConflictResolutionResult(verdict, newId, supersededId, candidates.Count, auditId,
            supersededId != null ? $"{verdict}: created {newId}, closed {supersededId}." : $"COEXIST: created {newId}.");
    }

    public static ConflictResolutionResult SupersedeFact(Brain brain, string oldFactId, string newFactText, string? validFrom = null, string sessionId = "", string actor = "mcp")
    {
        using var c = brain.Open();
        Init(c);
        KgFact? oldFact = null;
        using (var q = Brain.Cmd(c, "SELECT id,project,section,subject,predicate,object,fact_text,valid_from,valid_to,recorded_at,invalidated_at,session_id,provenance_5we FROM kg_facts WHERE id=$id", ("$id", oldFactId.Trim())))
        using (var r = q.ExecuteReader())
        {
            if (r.Read())
            {
                oldFact = new KgFact(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
                    r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
                    r.GetString(11), r.GetString(12));
            }
        }
        if (oldFact == null) throw new InvalidOperationException($"Fact '{oldFactId}' not found.");
        if (brain.Parts != null && !brain.Parts.Contains(oldFact.Section))
            throw new UnauthorizedAccessException($"Section '{oldFact.Section}' is locked for this app.");

        var now = Brain.D(DateTime.UtcNow);
        var vf = string.IsNullOrWhiteSpace(validFrom) ? now : validFrom.Trim();
        var newId = Guid.NewGuid().ToString("N")[..10];
        var newVecBlob = GetOrComputeEmbedding(brain, c, newFactText.Trim(), isQuery: false);
        var newFact = oldFact with { Id = newId, FactText = newFactText.Trim(), ValidFrom = vf, ValidTo = null, RecordedAt = now, InvalidatedAt = null, SessionId = sessionId };

        using var t = c.BeginTransaction();
        using (var upd = Brain.Cmd(c, "UPDATE kg_facts SET valid_to=$vt, invalidated_at=$ia WHERE id=$id", ("$vt", vf), ("$ia", now), ("$id", oldFact.Id)))
        {
            upd.Transaction = t;
            upd.ExecuteNonQuery();
        }
        WriteAudit(c, t, actor, "fact_supersede", "kg_facts", oldFact.Id,
            JsonSerializer.Serialize(oldFact), JsonSerializer.Serialize(oldFact with { ValidTo = vf, InvalidatedAt = now }));

        using (var ins = Brain.Cmd(c,
            "INSERT INTO kg_facts(id,project,section,subject,predicate,object,fact_text,valid_from,valid_to,recorded_at,invalidated_at,session_id,provenance_5we,embedding) VALUES($id,$p,$s,$su,$pr,$ob,$ft,$vf,NULL,$ra,NULL,$sid,$prov,$emb)",
            ("$id", newId), ("$p", newFact.Project), ("$s", newFact.Section), ("$su", newFact.Subject), ("$pr", newFact.Predicate), ("$ob", newFact.Object),
            ("$ft", newFact.FactText), ("$vf", vf), ("$ra", now), ("$sid", sessionId), ("$prov", newFact.Provenance5We), ("$emb", (object?)newVecBlob ?? DBNull.Value)))
        {
            ins.Transaction = t;
            ins.ExecuteNonQuery();
        }
        long auditId = WriteAudit(c, t, actor, "fact_insert", "kg_facts", newId, "", JsonSerializer.Serialize(newFact));
        t.Commit();
        return new ConflictResolutionResult(ConflictVerdict.SUPERSEDE, newId, oldFact.Id, 1, auditId, $"Superseded {oldFact.Id} with {newId}.");
    }

    // ---- Audit Log, Rollback & Temporal Pruning ----
    public static List<MemoryAuditEntry> GetAuditLog(Brain brain, int limit = 20)
    {
        using var c = brain.Open();
        Init(c);
        using var q = Brain.Cmd(c, $"SELECT id,ts,actor,op,target_table,target_id,before_json,after_json,rolled_back FROM memory_audit ORDER BY id DESC LIMIT {Math.Clamp(limit, 1, 100)}");
        using var r = q.ExecuteReader();
        var list = new List<MemoryAuditEntry>();
        while (r.Read())
            list.Add(new MemoryAuditEntry(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetInt64(8) != 0));
        return list;
    }

    public static string Rollback(Brain brain, long auditId, string actor = "mcp")
    {
        using var c = brain.Open();
        Init(c);
        MemoryAuditEntry? entry = null;
        using (var q = Brain.Cmd(c, "SELECT id,ts,actor,op,target_table,target_id,before_json,after_json,rolled_back FROM memory_audit WHERE id=$id", ("$id", auditId)))
        using (var r = q.ExecuteReader())
        {
            if (r.Read())
                entry = new MemoryAuditEntry(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetInt64(8) != 0);
        }
        if (entry == null) throw new InvalidOperationException($"Audit entry #{auditId} not found.");
        if (entry.RolledBack) return $"Audit #{auditId} was already rolled back.";

        using var t = c.BeginTransaction();
        if (entry.TargetTable == "core_memory")
        {
            if (string.IsNullOrEmpty(entry.BeforeJson))
            {
                using var del = Brain.Cmd(c, "DELETE FROM core_memory WHERE block_key=$k", ("$k", entry.TargetId));
                del.Transaction = t; del.ExecuteNonQuery();
            }
            else
            {
                var prev = JsonSerializer.Deserialize<CoreMemoryBlock>(entry.BeforeJson)!;
                using var put = Brain.Cmd(c, "INSERT OR REPLACE INTO core_memory(block_key,project,section,content,max_chars,updated_at) VALUES($k,$p,$s,$c,$m,$u)",
                    ("$k", prev.BlockKey), ("$p", prev.Project), ("$s", prev.Section), ("$c", prev.Content), ("$m", prev.MaxChars), ("$u", prev.UpdatedAt));
                put.Transaction = t; put.ExecuteNonQuery();
            }
        }
        else if (entry.TargetTable == "kg_facts")
        {
            if (string.IsNullOrEmpty(entry.BeforeJson))
            {
                using var del = Brain.Cmd(c, "DELETE FROM kg_facts WHERE id=$id", ("$id", entry.TargetId));
                del.Transaction = t; del.ExecuteNonQuery();
            }
            else
            {
                var prev = JsonSerializer.Deserialize<KgFact>(entry.BeforeJson)!;
                using var upd = Brain.Cmd(c, "UPDATE kg_facts SET valid_to=$vt, invalidated_at=$ia, fact_text=$ft WHERE id=$id",
                    ("$vt", (object?)prev.ValidTo ?? DBNull.Value), ("$ia", (object?)prev.InvalidatedAt ?? DBNull.Value), ("$ft", prev.FactText), ("$id", prev.Id));
                upd.Transaction = t; upd.ExecuteNonQuery();
            }
        }

        using (var mark = Brain.Cmd(c, "UPDATE memory_audit SET rolled_back=1 WHERE id=$id", ("$id", auditId)))
        {
            mark.Transaction = t; mark.ExecuteNonQuery();
        }
        WriteAudit(c, t, actor, "rollback", entry.TargetTable, entry.TargetId, entry.AfterJson, entry.BeforeJson);
        t.Commit();
        return $"Rolled back audit #{auditId} ({entry.Op} on {entry.TargetTable}:{entry.TargetId}).";
    }

    public static List<KgFact> AllFacts(Brain brain, string project = "", bool includeSuperseded = true, int limit = 160)
    {
        using var c = brain.Open();
        Init(c);
        var where = new List<string>();
        var args = new List<(string, object?)>();
        if (!string.IsNullOrWhiteSpace(project)) { where.Add("lower(project)=lower($p)"); args.Add(("$p", project.Trim())); }
        if (!includeSuperseded) where.Add("valid_to IS NULL AND invalidated_at IS NULL");
        var sql = "SELECT id,project,section,subject,predicate,object,fact_text,valid_from,valid_to,recorded_at,invalidated_at,session_id,provenance_5we FROM kg_facts"
            + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
            + $" ORDER BY recorded_at DESC LIMIT {Math.Clamp(limit, 1, 500)}";
        using var cmd = Brain.Cmd(c, sql, args.ToArray());
        using var r = cmd.ExecuteReader();
        var list = new List<KgFact>();
        while (r.Read())
        {
            var sec = r.GetString(2);
            var proj = r.GetString(1);
            if ((brain.Parts != null && !brain.Parts.Contains(sec)) || !brain.MayProject(proj)) continue;
            list.Add(new KgFact(r.GetString(0), proj, sec, r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
                r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
                r.GetString(11), r.GetString(12)));
        }
        return list;
    }

    public record ProjectTunnel(string Topic, List<string> Projects, int FactCount, string Sample);
    /// <summary>MemPalace-inspired cross-project tunnels: finds entities, tools, and decisions shared across two or more projects.</summary>
    public static List<ProjectTunnel> Tunnels(Brain brain, string project = "", int limit = 20)
    {
        var facts = AllFacts(brain, "", includeSuperseded: false, limit: 350);
        var byKey = new Dictionary<string, List<KgFact>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in facts)
        {
            foreach (var k in new[] { f.Subject, f.Object }.Where(x => x.Length >= 3 && x.Length <= 42))
            {
                if (!byKey.TryGetValue(k, out var l)) byKey[k] = l = new();
                l.Add(f);
            }
        }
        var tunnels = new List<ProjectTunnel>();
        foreach (var (topic, list) in byKey)
        {
            var projs = list.Select(x => x.Project).Where(p => p != "" && brain.MayProject(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (projs.Count < 2) continue;
            if (!string.IsNullOrWhiteSpace(project) && !projs.Contains(project.Trim(), StringComparer.OrdinalIgnoreCase)) continue;
            tunnels.Add(new ProjectTunnel(topic, projs, list.Count, Brain.First(list[0].FactText, 120)));
        }
        // Fallback/supplement with shared tech topics from chats if few KG facts exist yet
        if (tunnels.Count < limit)
        {
            using var c = brain.Open();
            using var q = Brain.Cmd(c, "SELECT c.project, COALESCE(NULLIF(m.thread_kind,''),''), c.source FROM chats c LEFT JOIN thread_metadata m ON m.thread_id=c.id WHERE c.pending=0 AND c.member='' AND c.project<>'' LIMIT 1200");
            using var r = q.ExecuteReader();
            var bySrc = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            while (r.Read())
            {
                var p = r.GetString(0); var s = r.GetString(2);
                if (Topics.Is(p) || !brain.MayProject(p) || s is "GitHub" or "LinkedIn" or "Notes") continue;
                if (!bySrc.TryGetValue(s, out var set)) bySrc[s] = set = new(StringComparer.OrdinalIgnoreCase);
                set.Add(p);
            }
            foreach (var (src, set) in bySrc.Where(kv => kv.Value.Count >= 2))
                if (!tunnels.Any(t => t.Topic.Equals(src, StringComparison.OrdinalIgnoreCase)))
                    tunnels.Add(new ProjectTunnel("AI: " + src, set.OrderBy(x => x).Take(8).ToList(), set.Count, $"Shared workflow across {set.Count} projects via {src}"));
        }
        return tunnels.OrderByDescending(t => t.Projects.Count).ThenByDescending(t => t.FactCount).Take(limit).ToList();
    }

    public static int PruneInvalidatedFacts(Brain brain, int olderThanDays = 90, string actor = "mcp")
    {
        olderThanDays = Math.Clamp(olderThanDays, 1, 3650);
        var cutoff = Brain.D(DateTime.UtcNow.AddDays(-olderThanDays));
        using var c = brain.Open();
        Init(c);
        using var t = c.BeginTransaction();
        using var del = Brain.Cmd(c, "DELETE FROM kg_facts WHERE valid_to IS NOT NULL AND invalidated_at IS NOT NULL AND invalidated_at < $cut", ("$cut", cutoff));
        del.Transaction = t;
        int n = del.ExecuteNonQuery();
        if (n > 0)
            WriteAudit(c, t, actor, "temporal_prune", "kg_facts", $"<{cutoff}", $"{{\"deleted\":{n}}}", "");
        t.Commit();
        return n;
    }

    private static long WriteAudit(SqliteConnection c, SqliteTransaction t, string actor, string op, string table, string targetId, string beforeJson, string afterJson)
    {
        using var cmd = Brain.Cmd(c,
            "INSERT INTO memory_audit(ts,actor,op,target_table,target_id,before_json,after_json,rolled_back) VALUES($ts,$ac,$op,$tb,$id,$bf,$af,0); SELECT last_insert_rowid();",
            ("$ts", Brain.D(DateTime.UtcNow)), ("$ac", actor), ("$op", op), ("$tb", table), ("$id", targetId), ("$bf", beforeJson), ("$af", afterJson));
        cmd.Transaction = t;
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }
}
