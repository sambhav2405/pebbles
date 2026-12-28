// Passes a chat to Pebbles on this PC through the browser's own private link. No internet address is contacted.
const HOST = 'com.pebbles.memory';
const send = m => new Promise(done => chrome.runtime.sendNativeMessage(HOST, m, r => { const e = chrome.runtime.lastError; done(e ? { ok: false, missing: true, retry: true, error: e.message } : r || { ok: false, retry: true }); }));
let line = Promise.resolve();
chrome.runtime.onMessage.addListener((m, from, answer) => {
  if (from.id !== chrome.runtime.id) return;
  if (m.kind === 'hello') { send({ kind: 'hello' }).then(answer); return true; }
  if (m.kind !== 'chat' || !from.tab || from.tab.incognito) return;
  line = line.then(async () => {
    const { off = [] } = await chrome.storage.local.get('off'); if (off.includes('*') || off.includes(m.source)) { answer({ ok: false }); return; }
    // the browser allows a limited size, so a very long chat goes in pieces
    let part = [], size = 0, all = { ok: true, added: 0 };
    const push = async () => { if (!part.length) return; const r = await send({ ...m, messages: part }); part = []; size = 0; if (!r.ok) all = r; else if (all.ok) all.added += r.added || 0; };
    for (const x of m.messages) { x.text = x.text.slice(0, 400000); if (size + x.text.length > 2000000) await push(); part.push(x); size += x.text.length; } await push();
    chrome.action.setBadgeBackgroundColor({ color: '#A33A2B' }); chrome.action.setBadgeText({ text: all.missing ? '!' : '' });
    if (all.ok && all.added) await chrome.storage.local.set({ last: { source: m.source, at: Date.now() } }); answer(all);
  }).catch(() => answer({ ok: false, retry: true })); return true;
});
// AI pages that were already open when the extension was added are read too, without reloading them
chrome.runtime.onInstalled.addListener(async () => { const c = chrome.runtime.getManifest().content_scripts[0]; for (const t of await chrome.tabs.query({ url: c.matches })) chrome.scripting.executeScript({ target: { tabId: t.id }, files: c.js }).catch(() => {}); });
