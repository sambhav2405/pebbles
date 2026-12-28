// Pebbles live relay. Passes locked pieces between the PCs of a team and keeps them for 30 days, so a PC that was off gets them later.
// It never has the team code, so it cannot read anything: only sizes, times and names that say nothing.
import { DurableObject } from "cloudflare:workers";

const DAY = 86400000, KEEP = 30 * DAY, MOST = 400_000_000, PIECE = 1_000_000, PAGE = 3_000_000;
const hex = b => [...new Uint8Array(b)].map(x => x.toString(16).padStart(2, "0")).join("");
const sha = async s => hex(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s)));

export default {
  async fetch(req, env) {
    const m = new URL(req.url).pathname.match(/^\/v1\/([0-9a-f]{64})$/);
    if (!m) return new Response("Pebbles relay 1");
    // only the teams of the owner may use this account's free allowance
    if (await sha(req.headers.get("X-Pebbles-Gate") ?? "") !== env.GATE) return new Response("no", { status: 403 });
    if (req.headers.get("Upgrade")?.toLowerCase() !== "websocket") return new Response("websocket only", { status: 426 });
    return env.ROOM.get(env.ROOM.idFromName(m[1])).fetch(req);
  }
};

export class Room extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env); this.sql = ctx.storage.sql;
    this.sql.exec("CREATE TABLE IF NOT EXISTS items(s INTEGER PRIMARY KEY AUTOINCREMENT, k TEXT UNIQUE, at INTEGER, d BLOB)");
    this.sql.exec("CREATE TABLE IF NOT EXISTS room(k TEXT PRIMARY KEY, v)");
    if (this.get("born") === undefined) this.set("born", crypto.randomUUID());
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair("ping", "pong"));
  }
  get(k) { return [...this.sql.exec("SELECT v FROM room WHERE k=?", k)][0]?.v; }
  set(k, v) { this.sql.exec("INSERT INTO room VALUES(?,?) ON CONFLICT(k) DO UPDATE SET v=excluded.v", k, v); }

  async fetch(req) {
    const pass = await sha(req.headers.get("Authorization") ?? ""), had = this.get("pass");
    if (had === undefined) this.set("pass", pass); else if (had !== pass) return new Response("no", { status: 403 });
    if (this.ctx.getWebSockets().length >= 100) return new Response("full", { status: 429 });
    const who = (req.headers.get("X-Pebbles-Who") ?? "").replace(/[^0-9a-f]/g, "").slice(0, 32), [mine, theirs] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(theirs); theirs.serializeAttachment({ who });
    if (await this.ctx.storage.getAlarm() === null) await this.ctx.storage.setAlarm(Date.now() + DAY);
    this.here(); return new Response(null, { status: 101, webSocket: mine });
  }

  // a frame: two bytes with the length of the head, the head as JSON, then the locked piece
  frame(head, d) {
    const h = new TextEncoder().encode(JSON.stringify(head)), p = d ? new Uint8Array(d) : new Uint8Array(0), o = new Uint8Array(2 + h.length + p.length);
    o[0] = h.length >> 8; o[1] = h.length & 255; o.set(h, 2); o.set(p, 2 + h.length); return o;
  }
  send(ws, head, d) { try { ws.send(this.frame(head, d)); } catch { } }
  here(gone) {
    const all = this.ctx.getWebSockets().filter(w => w !== gone && w.readyState === 1), who = [...new Set(all.map(w => w.deserializeAttachment()?.who))];
    for (const w of all) this.send(w, { t: "here", who });
  }

  webSocketMessage(ws, m) {
    if (typeof m === "string") return;
    const b = new Uint8Array(m); if (b.length < 2) return; const n = b[0] << 8 | b[1]; let h;
    try { h = JSON.parse(new TextDecoder().decode(b.subarray(2, 2 + n))); } catch { return ws.close(1008, "bad frame"); }
    if (h.t === "get") return this.page(ws, h.s | 0);
    if (h.t !== "put" && h.t !== "del" || !/^[0-9a-z./-]{1,120}$/.test(h.k ?? "")) return ws.close(1008, "bad frame");
    const d = b.slice(2 + n), del = h.t === "del", size = this.get("size") ?? 0; if (d.length > PIECE) return this.send(ws, { t: "no", n: h.n, why: "large" });
    try {
      let s = 0;
      this.ctx.storage.transactionSync(() => {
        const old = [...this.sql.exec("DELETE FROM items WHERE k=? RETURNING length(d) AS l", h.k)][0]?.l ?? 0;
        if (!del) s = [...this.sql.exec("INSERT INTO items(k,at,d) VALUES(?,?,?) RETURNING s", h.k, Date.now(), d)][0].s;
        this.set("size", size - old + (del ? 0 : d.length));
      });
      if (size > MOST) this.tidy();
      this.send(ws, { t: "ok", n: h.n, s });
      if (!del) { const f = this.frame({ t: "item", k: h.k, s }, d); for (const w of this.ctx.getWebSockets()) if (w !== ws) try { w.send(f); } catch { } }
    } catch (e) { this.send(ws, { t: "no", n: h.n, why: "limit" }); }
  }
  page(ws, since) {
    let size = 0, last = since, more = false;
    for (const r of this.sql.exec("SELECT s,k,d FROM items WHERE s>? ORDER BY s LIMIT 200", since)) {
      if (size > PAGE) { more = true; break; } this.send(ws, { t: "item", k: r.k, s: r.s, old: 1 }, r.d); size += r.d.byteLength; last = r.s; more = true;
    }
    this.send(ws, { t: "now", s: last, more, e: this.get("born") });
  }
  webSocketClose(ws, code) { try { ws.close(code === 1005 || code === 1006 ? 1000 : code); } catch { } this.here(ws); }
  webSocketError(ws) { this.here(ws); }

  // oldest first; whoever needs older chats has them from GitHub
  tidy() {
    let size = this.get("size") ?? 0; const old = Date.now() - KEEP;
    for (; ;) {
      const l = [...this.sql.exec("SELECT s,at,length(d) AS l FROM items ORDER BY s LIMIT 100")].filter(r => r.at < old || size > MOST * 0.9); if (!l.length) break;
      let to = 0; for (const r of l) { if (r.at >= old && size <= MOST * 0.9) break; to = r.s; size -= r.l; } if (!to) break; this.sql.exec("DELETE FROM items WHERE s<=?", to);
    }
    this.set("size", Math.max(0, size));
  }
  async alarm() {
    this.tidy(); const n = [...this.sql.exec("SELECT COUNT(*) AS n FROM (SELECT 1 FROM items LIMIT 1)")][0].n;
    if (n === 0 && this.ctx.getWebSockets().length === 0) { await this.ctx.storage.deleteAll(); return; } // an empty room costs nothing
    await this.ctx.storage.setAlarm(Date.now() + DAY);
  }
}
