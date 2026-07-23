// Trader Dash -> ZeroPro bridge content script.
// Runs ONLY while TraderDashBridge.exe is running. Auto-advances the entry screens,
// and loads the symbol on the link colour you pick in the HUD into ZeroPro.
(function () {
  'use strict';

  // Trader Dash's 9 link-selector colours.
  const LINK_COLORS = [
    'rgb(2, 157, 255)', 'rgb(4, 213, 255)', 'rgb(1, 255, 247)',
    'rgb(0, 236, 125)', 'rgb(211, 231, 87)', 'rgb(255, 163, 59)',
    'rgb(255, 88, 96)', 'rgb(255, 109, 246)', 'rgb(126, 109, 255)',
  ];

  const CFG = {
    RESCAN_MS: 1500,
    GATE_TIMEOUT: 600000,
    SYMBOL_RE: /^[A-Z][A-Z0-9.\-]{0,9}$/,
    AUTO_ADVANCE: true,
    SHOW_HUD: true,
  };

  let anchorColor = (() => {
    try { return localStorage.getItem('zpb_anchor_color') || LINK_COLORS[0]; }
    catch (e) { return LINK_COLORS[0]; }
  })();

  let lastSent = null;
  let lastSentAt = 0;
  let bridgeState = 'idle';
  let observed = new WeakSet();

  // ---- talk to the bridge via the service worker (no CORS/mixed-content) ----
  function bridge(path) {
    return new Promise((resolve) => {
      try {
        chrome.runtime.sendMessage({ type: 'get', path }, (resp) => {
          if (chrome.runtime.lastError || !resp) { resolve({ ok: false }); return; }
          resolve(resp);
        });
      } catch (e) { resolve({ ok: false }); }
    });
  }

  // ===================================================================
  // ENTRY GATES
  // ===================================================================
  function clickWhenPresent(matchFn) {
    let done = false;
    const tick = () => {
      if (done) return true;
      let el = null;
      try { el = matchFn(); } catch (e) { el = null; }
      if (el) { done = true; try { el.click(); } catch (e) {} }
      return done;
    };
    if (tick()) return;
    const mo = new MutationObserver(tick);
    mo.observe(document.documentElement, { subtree: true, childList: true });
    const iv = setInterval(() => { if (tick()) { clearInterval(iv); mo.disconnect(); } }, 700);
    setTimeout(() => { done = true; clearInterval(iv); mo.disconnect(); }, CFG.GATE_TIMEOUT);
  }

  const visibleByText = (selector, re) =>
    [...document.querySelectorAll(selector)].find(
      (e) => re.test((e.textContent || '').trim()) && e.getBoundingClientRect().width > 0
    ) || null;

  function acceptDisclaimerBtn() {
    const b = [...document.querySelectorAll('button')].find(
      (e) => /^accept$/i.test((e.textContent || '').trim()) && e.getBoundingClientRect().width > 0
    );
    if (!b) return null;
    let anc = b;
    for (let i = 0; i < 8 && anc; i++) {
      anc = anc.parentElement;
      if (anc && /disclaimer/i.test(anc.textContent || '')) return b;
    }
    return null;
  }

  function signInBtn() {
    const pw = document.querySelector('input[type="password"]');
    if (!pw || !pw.value) return null;
    return [...document.querySelectorAll('button, input[type="submit"], a')].find(
      (e) => /^sign in$/i.test((e.textContent || e.value || '').trim()) &&
             e.getBoundingClientRect().width > 0
    ) || null;
  }

  function runGates() {
    if (!CFG.AUTO_ADVANCE) return;
    const host = location.hostname;
    const path = location.pathname;
    if (host === 'www.warriortrading.com' && path.includes('/no-access')) {
      clickWhenPresent(signInBtn);
    } else if (host === 'www.warriortrading.com' && path.includes('/dashboard')) {
      clickWhenPresent(() => visibleByText('a', /^Click Here to Enter$/i));
    } else if (host === 'www.warriortrading.com' && path.includes('/chat-room-access')) {
      clickWhenPresent(() => visibleByText('a.btn-primary, a', /Enter the Platform/i));
    }
    if (host === 'chatroom.warriortrading.com') {
      clickWhenPresent(acceptDisclaimerBtn);
    }
  }

  // ===================================================================
  // SYMBOL WATCH
  // ===================================================================
  function anchorSymbolEls() {
    const els = [];
    document.querySelectorAll('.HeaderTop-symbolName').forEach((wrap) => {
      const tab = wrap.closest('.flexlayout__tab');
      if (!tab) return;
      const btn = tab.querySelector('.color-group-btn, [class*="color-group-btn"]');
      if (!btn) return;
      if (getComputedStyle(btn).backgroundColor !== anchorColor) return;
      els.push(wrap.querySelector('a') || wrap);
    });
    return els;
  }

  const readSymbol = (el) => (el.textContent || '').trim().toUpperCase();

  function sendSymbol(sym) {
    if (sym === lastSent) return;
    if (!CFG.SYMBOL_RE.test(sym)) return;
    lastSent = sym;
    lastSentAt = Date.now();
    updateHud(sym, 'sending');
    bridge(`/sym?s=${encodeURIComponent(sym)}`).then((r) => {
      const ok = r.ok && /^OK:/.test((r.text || '').trim());
      bridgeState = ok ? 'ok' : 'error';
      updateHud(sym, ok ? 'ok' : `bridge: ${(r.text || r.status || '').toString().slice(0, 20)}`);
    });
  }

  function onSymbolMaybeChanged() {
    const els = anchorSymbolEls();
    if (!els.length) { updateHud(null, 'no linked quote'); return; }
    const sym = readSymbol(els[0]);
    if (sym) sendSymbol(sym);
  }

  function attachObservers() {
    anchorSymbolEls().forEach((el) => {
      const wrap = el.closest('.HeaderTop-symbolName') || el;
      if (observed.has(wrap)) return;
      observed.add(wrap);
      new MutationObserver(onSymbolMaybeChanged).observe(wrap, {
        subtree: true, childList: true, characterData: true,
      });
    });
    onSymbolMaybeChanged();
  }

  function pingAlive() {
    // src=dash: this is the live Trader Dash tab. c: the synced link colour, so
    // the bridge status window can display it. s: the current symbol, so a
    // freshly (re)started bridge loads it right away instead of waiting for the
    // next symbol change.
    const els = anchorSymbolEls();
    const sym = els.length ? readSymbol(els[0]) : '';
    let path = `/alive?src=dash&c=${encodeURIComponent(anchorColor)}`;
    if (CFG.SYMBOL_RE.test(sym)) path += `&s=${encodeURIComponent(sym)}`;
    bridge(path).then((r) => {
      if (r.ok) { if (bridgeState !== 'ok') { bridgeState = 'ok'; updateHud(lastSent, 'connected'); } }
      else { bridgeState = 'error'; updateHud(lastSent, 'bridge offline?'); }
    });
  }

  // ---- HUD (colour swatch + collapsible 9-colour picker) ----
  let hudEl, hudPicker, hudDot, hudCur, hudStatus;

  // Host = the SplitPane content container (full height, shifts with the left
  // menu), so the HUD lives in the DOM at the bottom-left footer line, below the
  // scanners, and moves with the menu instead of floating over the page.
  function hudHost() {
    return document.querySelector('.SplitPane.horizontal') ||
           document.querySelector('[class*="SplitPane"]') ||
           document.querySelector('.flexlayout__layout') || document.body;
  }

  function ensureHud() {
    if (!CFG.SHOW_HUD) return;
    if (hudEl) {
      // re-attach if flexlayout re-rendered and dropped it
      const host = hudHost();
      if (hudEl.parentElement !== host) host.appendChild(hudEl);
      return;
    }
    hudEl = document.createElement('div');
    Object.assign(hudEl.style, {
      position: 'absolute', left: '6px', bottom: '8px', zIndex: 2147483647,
      font: '12px/1.4 Menlo, Consolas, monospace', color: '#e6e6e6',
      background: 'rgba(10,20,35,.94)', border: '1px solid #2b3a55',
      borderRadius: '7px', padding: '6px 9px', userSelect: 'none',
      boxShadow: '0 2px 10px rgba(0,0,0,.5)',
    });
    const line1 = document.createElement('div');
    Object.assign(line1.style, { display: 'flex', alignItems: 'center', gap: '6px', whiteSpace: 'nowrap' });
    hudDot = document.createElement('span'); hudDot.textContent = '●';
    const label = document.createElement('span'); label.textContent = 'TraderDash Bridge';
    hudCur = document.createElement('span');
    Object.assign(hudCur.style, { width: '12px', height: '12px', borderRadius: '3px',
      display: 'inline-block', border: '1px solid rgba(255,255,255,.4)', cursor: 'pointer' });
    hudCur.title = 'click to change the synced link colour';
    hudCur.addEventListener('click', (e) => { e.stopPropagation(); togglePicker(); });
    hudStatus = document.createElement('b');
    const suffix = document.createElement('span'); suffix.textContent = 'to ZeroPro'; suffix.style.opacity = '.75';
    line1.append(hudDot, label, hudCur, hudStatus, suffix);
    hudEl.append(line1);
    hudHost().appendChild(hudEl);
    // Picker is a fixed popover on document.body so it overlays everything and
    // is never clipped by the layout. Opened above the swatch (see openPicker).
    hudPicker = document.createElement('div');
    Object.assign(hudPicker.style, {
      position: 'fixed', display: 'none', gap: '4px', zIndex: 2147483647,
      background: 'rgba(10,20,35,.98)', border: '1px solid #2b3a55',
      borderRadius: '7px', padding: '6px', boxShadow: '0 4px 16px rgba(0,0,0,.6)',
    });
    document.body.appendChild(hudPicker);
    if (!window.__zpbPickerAway) {
      window.__zpbPickerAway = true;
      document.addEventListener('click', (e) => {
        if (hudPicker && hudPicker.style.display !== 'none' &&
            !hudPicker.contains(e.target) && e.target !== hudCur) closePicker();
      });
    }
    buildPicker();
  }
  function openPicker() {
    if (!hudPicker) return;
    const r = hudCur.getBoundingClientRect();
    hudPicker.style.display = 'flex';
    hudPicker.style.left = Math.round(r.left) + 'px';
    hudPicker.style.bottom = Math.round(window.innerHeight - r.top + 6) + 'px'; // above the swatch
  }
  function closePicker() { if (hudPicker) hudPicker.style.display = 'none'; }
  function togglePicker() {
    if (!hudPicker) return;
    if (hudPicker.style.display === 'none') openPicker(); else closePicker();
  }
  function buildPicker() {
    if (!hudPicker) return;
    hudPicker.innerHTML = '';
    LINK_COLORS.forEach((c) => {
      const s = document.createElement('div');
      Object.assign(s.style, {
        width: '16px', height: '16px', borderRadius: '3px', background: c, cursor: 'pointer',
        boxSizing: 'border-box',
        border: c === anchorColor ? '2px solid #fff' : '2px solid rgba(0,0,0,.45)',
      });
      s.title = 'sync this link colour';
      s.addEventListener('click', () => setAnchorColor(c));
      hudPicker.appendChild(s);
    });
  }
  function updateHud(sym, status) {
    if (!CFG.SHOW_HUD) return;
    ensureHud();
    if (!hudEl) return;
    hudDot.style.color = bridgeState === 'ok' ? '#25c26e' : bridgeState === 'error' ? '#ff5252' : '#c9a227';
    hudCur.style.background = anchorColor;
    let text, color;
    if (status === 'no linked quote') { text = 'no linked quote'; color = '#c9a227'; }
    else if (bridgeState === 'error')  { text = 'offline';        color = '#ff5252'; }
    else if (sym)                      { text = sym;              color = anchorColor; }
    else                               { text = '…';         color = '#c9a227'; }
    hudStatus.textContent = text;
    hudStatus.style.color = color;
  }
  function setAnchorColor(color) {
    anchorColor = color;
    try { localStorage.setItem('zpb_anchor_color', color); } catch (e) {}
    lastSent = null;
    observed = new WeakSet();
    buildPicker();
    closePicker();
    pingAlive();               // tell the bridge about the new colour right away
    onSymbolMaybeChanged();
    attachObservers();
  }

  // ===================================================================
  function checkBridge(cb) { bridge('/health').then((r) => cb(!!r.ok)); }

  function start() {
    // Do NOTHING unless TraderDashBridge.exe is running.
    checkBridge((alive) => {
      if (!alive) return;
      runGates();
      if (location.hostname === 'chatroom.warriortrading.com') {
        ensureHud();
        attachObservers();
        setInterval(attachObservers, CFG.RESCAN_MS);
        pingAlive();
        setInterval(pingAlive, 2000);
      } else {
        // Login/entry pages: the extension is alive but the dash isn't up yet.
        bridge('/alive?src=ext');
        setInterval(() => bridge('/alive?src=ext'), 2000);
      }
    });
  }
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', start);
  } else {
    start();
  }
})();
