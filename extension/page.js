// Reads the questions and answers on an AI's own chat page and hands them to Pebbles on this PC.
// It only reads. It never clicks, types or changes the page, and it does nothing on pages without a saved chat.
(() => {
  // words that belong to the page and not to the chat: names of icons and hidden labels for screen readers
  const ICON = /^(?:[a-z]+(?:_[a-z0-9]+)+|edit|refresh|mic|flag|add|share|You said:?|Gemini said:?|ChatGPT said:?|Show thinking|Conversation with Gemini|Copy|Edit|Retry|Share)$/;
  const clean = s => s.split('\n').filter(l => !ICON.test(l.trim())).join('\n').replace(/\n{3,}/g, '\n\n').trim();
  // a formula is drawn from many small pieces, so its source is taken. Not in the first words, because known messages are recognised by those.
  const text = e => {
    let t = e.innerText || '', at = 120;
    for (const m of e.querySelectorAll('[data-math], .katex')) {
      if (m.parentElement.closest('[data-math], .katex')) continue; const raw = m.innerText || '', tex = (m.dataset.math || m.querySelector('annotation[encoding="application/x-tex"]')?.textContent || '').trim(); if (!raw.trim() || !tex) continue;
      const i = t.indexOf(raw, at); if (i < 0) continue; t = t.slice(0, i) + '$' + tex + '$' + t.slice(i + raw.length); at = i + tex.length + 2;
    }
    return clean(t);
  };
  const HIDDEN = '.cdk-visually-hidden,.sr-only,.visually-hidden,button,mat-icon,script,style,noscript,textarea,[contenteditable="true"]';

  // Pages change their inner names often. Nearly all of them have a "good answer" button under each answer, so the chat can be found from those.
  const LIKE = 'button,[role="button"],mat-icon';
  const isLike = e => /thumb_up|thumbs?[ -]?up|good response|good answer|^like$/i.test([e.getAttribute('aria-label'), e.dataset.testid, e.getAttribute('fonticon'), e.dataset.matIconName, e.childElementCount < 3 ? e.textContent.trim() : ''].filter(Boolean).join('\n').split('\n').find(x => /thumb|good|like/i.test(x)) || '');
  function scroller(e) { for (let x = e.parentElement; x && x !== document.body; x = x.parentElement) if (x.scrollHeight > x.clientHeight + 40 && /auto|scroll|overlay/.test(getComputedStyle(x).overflowY)) return x; return null; }
  function between(root, after, before) {
    let out = '', block = null; const w = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    for (let n = w.nextNode(); n; n = w.nextNode()) {
      if (after && !(after.compareDocumentPosition(n) & 4) || after?.contains(n)) continue; if (before.contains(n) || !(before.compareDocumentPosition(n) & 2)) break;
      if (!n.data.trim() || n.parentElement.closest(HIDDEN)) continue; const b = n.parentElement.closest('p,li,pre,h1,h2,h3,h4,h5,h6,div,section,article'); out += (block && b !== block ? '\n' : '') + n.data; block = b;
    }
    return clean(out);
  }
  function byButtons() {
    const likes = [...document.querySelectorAll(LIKE)].filter(isLike).filter((e, i, l) => !l.some(o => o !== e && o.contains(e))); if (!likes.length) return []; const root = scroller(likes[0]) || likes[0].closest('main,[role=main]'); if (!root) return []; const list = []; let prev = null;
    for (const like of likes) {
      if (!root.contains(like) || prev?.contains(like)) continue; let r = like, up = like.parentElement;
      while (up && up !== root && !likes.some(o => o !== like && up.contains(o)) && !(prev && up.contains(prev))) { const was = text(r); if (was.length >= 40 || was && r.querySelector('p,li,pre,table') && !text(up).startsWith(was)) break; r = up; up = up.parentElement; } // stops before the question comes in
      const ask = between(root, prev, r), said = text(r); if (ask) list.push({ role: 'user', text: ask }); if (said) list.push({ role: 'ai', text: said }); prev = r;
    }
    return list;
  }
  const by = (user, ai) => () => [...document.querySelectorAll(`${user},${ai}`)].filter(e => !e.parentElement.closest(`${user},${ai}`)).map(e => ({ role: e.matches(user) ? 'user' : 'ai', text: text(e) }));
  const SITES = {
    'chatgpt.com': { source: 'ChatGPT', id: /\/c\/([0-9a-f-]{20,})/, read: () => [...document.querySelectorAll('[data-message-author-role]')].filter(e => ['user', 'assistant'].includes(e.dataset.messageAuthorRole)).map(e => ({ role: e.dataset.messageAuthorRole === 'user' ? 'user' : 'ai', text: text(e), id: e.dataset.messageId || '' })) },
    'claude.ai': { source: 'Claude.ai', id: /\/chat\/([0-9a-f-]{20,})/, read: by('[data-testid="user-message"]', '.font-claude-response, .font-claude-message') },
    'gemini.google.com': { source: 'Gemini', id: /\/app\/([0-9a-f]{8,})/, read: () => [...document.querySelectorAll('user-query, model-response')].map(e => e.localName === 'user-query' ? { role: 'user', text: [...e.querySelectorAll('.query-text-line')].map(text).join('\n').trim() || text(e.querySelector('.query-text') || e) } : { role: 'ai', text: text(e.querySelector('message-content') || e) }) },
    'aistudio.google.com': { source: 'AI Studio', id: /\/prompts\/([\w-]{15,})/ },
    'chat.deepseek.com': { source: 'DeepSeek', id: /\/s\/([0-9a-f-]{20,})/ },
    'www.perplexity.ai': { source: 'Perplexity', id: /\/search\/([\w.-]{12,})/ },
    'grok.com': { source: 'Grok', id: /\/(?:c|chat)\/([0-9a-f-]{20,})/ },
    'copilot.microsoft.com': { source: 'Copilot', id: /\/chats\/([\w-]{12,})/ },
    'www.meta.ai': { source: 'Meta AI', id: /\/(?:c|prompt)\/([\w-]{8,})/ },
    'meta.ai': { source: 'Meta AI', id: /\/(?:c|prompt)\/([\w-]{8,})/ },
    'web.whatsapp.com': {
      source: 'Meta AI',
      id: () => /^meta\s*ai$/i.test((document.querySelector('#main header span[title], #main header span[dir="auto"]')?.textContent || '').trim()) ? 'whatsapp-meta-ai' : null,
      read: () => {
        const hdr = (document.querySelector('#main header span[title], #main header span[dir="auto"]')?.textContent || '').trim();
        if (!/^meta\s*ai$/i.test(hdr)) return [];
        return [...document.querySelectorAll('#main div.message-in, #main div.message-out')]
          .map(e => ({ role: e.classList.contains('message-out') ? 'user' : 'ai', text: text(e.querySelector('.copyable-text') || e) }))
          .filter(m => m.text);
      }
    }
  };
  const site = SITES[location.hostname]; if (!site || window.__pebbles) return; window.__pebbles = true;
  let sent = new Map(), chat = '', timer = 0, last = '', first = 0, empty = 0, seen = 0;
  const hash = s => { let h = 5381; for (let i = 0; i < s.length; i++) h = (h * 33 ^ s.charCodeAt(i)) >>> 0; return h + ':' + s.length; };
  const temporary = () => /[?&](temporary-chat=true|incognito)/.test(location.search);

  function look() {
    timer = 0; if (!chrome.runtime?.id) { eyes.disconnect(); return; } // the extension was updated or removed
    const id = temporary() ? null : (typeof site.id === 'function' ? site.id() : (location.pathname.match(site.id) || [])[1]); if (!id) return;
    if (id !== chat) { chat = id; sent = new Map(); last = ''; empty = seen = 0; }
    let list = site.read ? site.read().filter(m => m.text) : [], whole = false; if (!list.some(m => m.role === 'ai')) { const other = byButtons(); if (other.length > list.length) list = other; }
    // a page Pebbles does not know in detail, or whose design changed: the visible text as one piece
    if (!list.length && site.read && ++empty < 8) { soon(3000); return; } // the page is still loading
    if (!list.length) { const boxes = [...document.querySelectorAll('main,[role=main],main *')].filter(e => !e.closest('nav,aside,header,footer,[role=navigation]') && !e.querySelector('nav,aside,[role=navigation],side-navigation,bard-sidenav') && e.innerText?.length > 40); const t = boxes.length ? text(boxes[0]) : ''; if (t.length < 40) return; list = [{ role: 'ai', text: t }]; whole = true; }
    // an answer that is still being written is saved when it stands still
    const now = hash(list.map(m => m.text).join('\n')); if (now !== last) { last = now; if (!first) first = Date.now(); if (Date.now() - first < 60000) { soon(2500); return; } } first = 0;
    const fresh = list.filter(m => { const k = m.id || m.role + hash(m.text); return sent.get(k) !== hash(m.text); }); if (!fresh.length) return;
    chrome.runtime.sendMessage({ kind: 'chat', source: site.source, id, whole, title: document.title, messages: list }, r => {
      if (chrome.runtime.lastError || !r?.ok || id !== chat) { if (r?.retry) soon(15000); return; } seen = list.length; for (const m of fresh) sent.set(m.id || m.role + hash(m.text), hash(m.text));
    });
  }
  function soon(ms) { if (!timer) timer = setTimeout(look, ms); }
  // the menu of the extension asks how this page is doing
  chrome.runtime.onMessage.addListener((m, from, answer) => { if (m.kind === 'page') answer({ chat, seen, waiting: !!timer }); });
  const eyes = new MutationObserver(() => soon(2000)); eyes.observe(document.body, { childList: true, subtree: true, characterData: true }); soon(2500);
})();
