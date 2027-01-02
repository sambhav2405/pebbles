const NAMES = { 'ChatGPT': 'ChatGPT', 'Claude.ai': 'Claude', 'Gemini': 'Gemini', 'AI Studio': 'AI Studio', 'DeepSeek': 'DeepSeek', 'Perplexity': 'Perplexity', 'Grok': 'Grok', 'Copilot': 'Copilot', 'Meta AI': 'Meta AI' };
(async () => {
  let { off = [], last } = await chrome.storage.local.get(['off', 'last']); const all = document.getElementById('all'), box = document.getElementById('sites');
  const show = () => { all.checked = !off.includes('*'); for (const i of box.querySelectorAll('input')) { i.checked = !off.includes(i.value); i.disabled = !all.checked; } };
  const flip = v => { off = off.includes(v) ? off.filter(x => x !== v) : [...off, v]; chrome.storage.local.set({ off }); show(); };
  for (const [v, n] of Object.entries(NAMES)) { const l = document.createElement('label'), i = document.createElement('input'); i.type = 'checkbox'; i.value = v; i.onchange = () => flip(v); l.append(n, i); box.append(l); }
  all.onchange = () => flip('*'); show();
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true }); if (tab) chrome.tabs.sendMessage(tab.id, { kind: 'page' }, r => { void chrome.runtime.lastError; document.getElementById('page').textContent = !r ? '' : !r.chat ? 'No saved chat is open on this page.' : r.seen ? `This chat: ${r.seen} messages are in Pebbles. Scroll up to add older ones.` : 'Reading this chat.'; });
  chrome.runtime.sendMessage({ kind: 'hello' }, r => { document.getElementById('state').textContent = r?.ok ? (last ? `Connected. Last saved: ${NAMES[last.source]}, ${new Date(last.at).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}` : 'Connected. Open a chat and it is saved.') : 'Not connected. In Pebbles open Settings, Save browser chats automatically, and press Set up.'; });
})();
