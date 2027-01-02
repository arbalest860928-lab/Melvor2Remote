(() => {
  'use strict';

  const STORAGE_TOKEN = 'm2r_token';
  const STORAGE_BANK_TAB = 'm2r_bank_tab';
  const STORAGE_SOUND = 'm2r_sound';
  const STORAGE_HUB_SUB = 'm2r_hub_sub';
  const STORAGE_COMBAT_SUB = 'm2r_combat_sub';
  const STORAGE_FOLDED = 'm2r_folded';
  const STORAGE_SHOP_VIEW = 'm2r_shop_view';

  const STORAGE_TICKET = 'm2r_ticket';
  const STORAGE_LOCALE = 'm2r_locale';
  const STORAGE_HOME_NAME = 'm2r_home_name';
  const STORAGE_COMPUTERS = 'm2r_computers';
  const SESSION_OPEN = 'm2r_open';
  const SESSION_PAGE = 'm2r_page';

  // ---- Computers this phone is paired with ----
  // The one that serves this page has url ''. The others are { url, name, token }, kept only on this phone.
  const otherComputers = () => {
    try { return JSON.parse(localStorage.getItem(STORAGE_COMPUTERS)) || []; } catch { return []; }
  };
  const allComputers = () => [{
    url: '',
    name: localStorage.getItem(STORAGE_HOME_NAME) || '',
    token: localStorage.getItem(STORAGE_TOKEN) || '',
  }, ...otherComputers()];
  function saveComputer(url, changes) {
    if (!url) {
      if (changes.token != null) localStorage.setItem(STORAGE_TOKEN, changes.token);
      if (changes.name != null) localStorage.setItem(STORAGE_HOME_NAME, changes.name);
      return;
    }
    const list = otherComputers();
    const known = list.find((c) => c.url === url);
    if (known) Object.assign(known, changes);
    else list.push(Object.assign({ url, name: '', token: '' }, changes));
    localStorage.setItem(STORAGE_COMPUTERS, JSON.stringify(list));
  }

  const state = {
    computerUrl: '',
    token: localStorage.getItem(STORAGE_TOKEN) || '',
    tab: 'overview',
    hubSub: localStorage.getItem(STORAGE_HUB_SUB) || 'bank',
    combatSub: localStorage.getItem(STORAGE_COMBAT_SUB) || 'fight',
    selectedSkillId: '',
    centeredSkillId: '',
    selectedSkillCatId: '',
    selectedFarmCatId: '',
    selectedAreaCatId: '',
    selectedBankTab: localStorage.getItem(STORAGE_BANK_TAB) || 'all',
    selectedShopCatId: '',
    shopView: localStorage.getItem(STORAGE_SHOP_VIEW) === 'owned' ? 'owned' : 'open', // Purchases still to buy, or bought.
    bankSearch: '',
    gainsWindow: 60,
    folded: new Set((localStorage.getItem(STORAGE_FOLDED) || '').split(',').filter(Boolean)), // Combat sections: stance, xp.
    lockedQuestsOpen: false,
    completedQuestsOpen: false,
    expandedCompCats: {},
    openAreas: new Set(), // Combat areas start collapsed.
    openDetails: new Set(), // Ids of the skill cards whose drawer is out. Leaving the page closes them.
    openNodes: {}, // Constellations whose bonuses are open: { [id]: { tab, data, version } }
    soundEnabled: localStorage.getItem(STORAGE_SOUND) === '1',

    snapshot: null,
    snapshotPolling: false,
    tabFetchSeq: 0,
    tabAppliedSeq: 0,
    pendingPassive: '', // Farming or Ranching command on its way, so a second tap cannot send it again.
    pendingSkill: null, // Recipe whose start/stop was tapped and not answered yet: { recId, stopping }
    skills: null,
    bank: null,
    shop: null,
    quests: null,
    completion: null,

    lastConnectedOk: true,
    isScrolling: false,
    scrollTimer: 0,
    toastTimer: 0,
    lastAlertKey: '',
    locale: localStorage.getItem(STORAGE_LOCALE) || 'zh-Hant',
  };

  const isStandalone = () =>
    window.navigator.standalone === true ||
    window.matchMedia('(display-mode: standalone)').matches;

  const isZh = () => (state.locale || '').toLowerCase().startsWith('zh');
  const T = (zh, en) => (isZh() ? zh : en);
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const fmtFull = (n) => Math.round(Number(n || 0)).toLocaleString('en-US');
  // Every number on screen goes through fmt. From one million up it is shortened to M, B or T, the same in every
  // language and cut rather than rounded, so it never shows more than there is. Use fmtFull only where the
  // exact number matters (choosing how many to buy or sell). ShortNumber.cs does the same for server texts.
  const fmt = (n) => {
    const v = Math.round(Number(n || 0));
    const [size, unit] = v >= 1e12 ? [1e12, 'T'] : v >= 1e9 ? [1e9, 'B'] : v >= 1e6 ? [1e6, 'M'] : [0, ''];
    return size ? (Math.floor(v / (size / 100)) / 100).toLocaleString('en-US') + unit : fmtFull(v);
  };
  const fmtTime = (sec) => {
    sec = Math.max(0, Math.round(sec || 0));
    const h = Math.floor(sec / 3600);
    const m = Math.floor((sec % 3600) / 60);
    const s = sec % 60;
    if (h > 0) return `${h}h ${m}m`;
    if (m > 0) return `${m}m ${s}s`;
    return `${s}s`;
  };
  const ICON_RETRY_MS = [1500, 5000, 15000];
  const iconSrc = (url) => {
    if (!url) return '';
    return state.computerUrl + url + (url.includes('?') ? '&' : '?') + 'token=' + encodeURIComponent(state.token);
  };
  const imgTag = (url, cls = 'game-icon') =>
    url ? `<img class="${cls}" src="${esc(iconSrc(url))}" alt="" loading="lazy" />` : `<span class="${cls}"></span>`;

  document.addEventListener('error', (e) => {
    const t = e.target;
    if (t && t.tagName === 'IMG' && t.classList.contains('game-icon')) {
      t.style.visibility = 'hidden';
      // Panels are patched in place, so a failed icon is no longer recreated by the next render.
      // Retry transient failures (busy game thread, dropped connection) with backoff.
      const tries = t.iconTries || 0;
      if (tries >= ICON_RETRY_MS.length) return;
      t.iconTries = tries + 1;
      const src = t.getAttribute('src');
      setTimeout(() => {
        if (t.isConnected && t.getAttribute('src') === src) t.setAttribute('src', src);
      }, ICON_RETRY_MS[tries]);
    }
  }, true);
  document.addEventListener('load', (e) => {
    const t = e.target;
    if (t && t.tagName === 'IMG' && t.classList.contains('game-icon')) t.style.visibility = '';
  }, true);

  // ---- In-place DOM patching ----
  // Panels are re-rendered every second. Replacing innerHTML recreated every <img>, and Safari decodes
  // new images asynchronously, so all icons blinked whenever one number changed. Patching keeps the
  // existing nodes and touches only what differs.
  function on(el, type, handler) {
    el['on' + type] = handler; // Assign (not add) so re-wiring a kept node replaces its handler.
  }

  const nodeKey = (n) => (n.nodeType === 1 ? n.getAttribute('data-key') || n.id || '' : '');

  function canPatch(oldNode, newNode) {
    if (oldNode.nodeType !== newNode.nodeType || oldNode.nodeName !== newNode.nodeName) return false;
    if (nodeKey(oldNode) !== nodeKey(newNode)) return false;
    // A different icon gets a new node, otherwise the previous picture shows until the new one loads.
    return oldNode.nodeName !== 'IMG' || oldNode.getAttribute('src') === newNode.getAttribute('src');
  }

  function patchNode(oldNode, newNode) {
    if (oldNode.nodeType !== 1) {
      if (oldNode.nodeValue !== newNode.nodeValue) oldNode.nodeValue = newNode.nodeValue;
      return;
    }
    oldNode.onclick = null;
    oldNode.oninput = null;
    for (const { name } of [...oldNode.attributes]) {
      if (newNode.hasAttribute(name)) continue;
      if (oldNode.nodeName === 'IMG' && name === 'style') continue; // Owned by the load/error handlers.
      oldNode.removeAttribute(name);
    }
    for (const { name, value } of [...newNode.attributes]) {
      if (oldNode.getAttribute(name) !== value) oldNode.setAttribute(name, value);
    }
    if (oldNode.nodeName === 'INPUT') {
      if (oldNode !== document.activeElement) oldNode.value = newNode.value;
      return;
    }
    patchChildren(oldNode, newNode);
  }

  function patchChildren(oldParent, newParent) {
    const keyed = new Map();
    for (const c of oldParent.childNodes) {
      const k = nodeKey(c);
      if (k) keyed.set(k, c);
    }
    let cursor = oldParent.firstChild;
    for (const next of [...newParent.childNodes]) {
      const k = nodeKey(next);
      const match = k ? keyed.get(k) : cursor;
      if (match && canPatch(match, next)) {
        if (k) keyed.delete(k);
        if (match === cursor) cursor = cursor.nextSibling;
        else oldParent.insertBefore(match, cursor);
        patchNode(match, next);
      } else if (!k && cursor && !nodeKey(cursor)) {
        const stale = cursor;
        cursor = cursor.nextSibling;
        oldParent.replaceChild(next, stale);
      } else {
        oldParent.insertBefore(next, cursor);
      }
    }
    while (cursor) {
      const stale = cursor;
      cursor = cursor.nextSibling;
      stale.remove();
    }
  }

  function patchHtml(el, html) {
    const tpl = document.createElement('template');
    tpl.innerHTML = html;
    patchChildren(el, tpl.content);
  }

  function formatGainsWindowLabel(min) {
    min = Number(min || 60);
    if (min === 60) return T('最近 1 小時', 'Last 1h');
    if (min === 240) return T('最近 4 小時', 'Last 4h');
    if (min === 720) return T('最近 12 小時', 'Last 12h');
    if (min === 1440) return T('最近 24 小時', 'Last 24h');
    if (min < 60) return T(`最近 ${min} 分鐘`, `Last ${min}m`);
    const hrs = min / 60;
    return T(`最近 ${Number.isInteger(hrs) ? hrs : hrs.toFixed(1)} 小時`, `Last ${Number.isInteger(hrs) ? hrs : hrs.toFixed(1)}h`);
  }

  // ---- Toast (top overlay, pointer-events: none) ----
  function showToast(text, isError = false, durationMs = 2200) {
    const el = document.getElementById('top-toast');
    if (!el) return;
    el.textContent = text;
    el.classList.toggle('error', !!isError);
    el.classList.add('show');
    clearTimeout(state.toastTimer);
    state.toastTimer = setTimeout(() => el.classList.remove('show'), durationMs);
  }

  // ---- Scroll lock guard (prevents structural rebuilds while user drags/scrolls) ----
  const mainScroll = document.getElementById('main-scroll');
  function markScrolling() {
    state.isScrolling = true;
    clearTimeout(state.scrollTimer);
    state.scrollTimer = setTimeout(() => { state.isScrolling = false; }, 600);
  }
  if (mainScroll) {
    mainScroll.addEventListener('touchstart', markScrolling, { passive: true });
    mainScroll.addEventListener('touchmove', markScrolling, { passive: true });
    mainScroll.addEventListener('scroll', markScrolling, { passive: true });
    mainScroll.addEventListener('scroll', syncStatusFloat, { passive: true });
  }

  // How the phone and the game are connected: colour, name of the state, text beside the name, and text when it has just changed.
  function connectionStatus() {
    const snap = state.snapshot;
    if (!state.lastConnectedOk) return ['err', 'lost', T('重連中', 'Reconnecting')];
    if (snap?.isComputingOffline) return ['warn', 'offline', T('計算離線中', 'Offline calc')];
    if (snap && !snap.allowControls) return ['warn', 'view', T('唯讀', 'View only')];
    return ['ok', 'ok', '', T('已連線', 'Connected')]; // Healthy: the dot alone is enough, except right after a change.
  }

  // The page can cover the title row, which shows the connection. A change then floats above everything for a moment,
  // and a lost connection stays there until it is back, as no button works meanwhile.
  const STATUS_FLOAT_MS = 4000;
  const TITLE_COVERED_PX = 40; // Scrolled this far, half of the connection in the title row is gone.
  function floatStatusChange([colour, name, text, changedText]) {
    const last = state.shownStatus;
    state.shownStatus = name;
    if (last == null || last === name) return;
    document.getElementById('float-dot').className = 'status-dot ' + colour;
    document.getElementById('float-char').textContent = state.snapshot?.characterName || 'Melvor2';
    document.getElementById('float-text').textContent = changedText || text;
    state.isStatusFloating = true;
    clearTimeout(state.statusFloatTimer);
    if (name !== 'lost') state.statusFloatTimer = setTimeout(() => { state.isStatusFloating = false; syncStatusFloat(); }, STATUS_FLOAT_MS);
    syncStatusFloat();
  }
  function syncStatusFloat() {
    document.getElementById('status-float').classList.toggle('show', !!state.isStatusFloating && mainScroll.scrollTop > TITLE_COVERED_PX);
  }

  // After another skill or category is chosen from the floating tabs, its list starts right below them.
  function scrollToListStart() {
    const bar = document.querySelector('.skill-bar');
    if (!bar) return;
    const top = document.getElementById('main-content').offsetTop - parseFloat(getComputedStyle(bar).top);
    if (mainScroll.scrollTop > top) mainScroll.scrollTop = top;
  }

  // ---- Real screen height on iOS Home Screen apps ----
  // With a translucent status bar, iOS lays the page out in a viewport that is shorter than the screen
  // by the top safe area, although it paints the whole screen. dvh / svh / 100% / bottom:0 all inherit
  // that, so everything docked to the bottom floated above it by the notch height.
  // Without it (icons added since the status bar changed), the page starts below the status bar and the top safe
  // area is 0, but vh may still count the status bar, so take the height of the viewport itself.
  function syncAppHeight() {
    if (window.navigator.standalone !== true) return;
    const probe = document.createElement('div');
    probe.style.cssText = 'position:fixed;visibility:hidden;padding:env(safe-area-inset-top,0px) 0 env(safe-area-inset-bottom,0px)';
    document.body.appendChild(probe);
    const insets = probe.offsetHeight;
    const topInset = parseFloat(getComputedStyle(probe).paddingTop);
    probe.remove();
    const portrait = window.matchMedia('(orientation: portrait)').matches;
    const { width, height } = window.screen; // iOS reports portrait dimensions in both orientations.
    const full = portrait ? Math.max(width, height) : Math.min(width, height);
    const gap = full - window.innerHeight;
    const root = document.documentElement.style;
    if (portrait && !topInset) {
      root.setProperty('--app-height', document.documentElement.clientHeight + 'px');
      return;
    }
    // A larger gap means the app really is in a smaller window (iPad Split View / Stage Manager).
    if (gap >= 0 && gap <= insets + 1) root.setProperty('--app-height', full + 'px');
    else root.removeProperty('--app-height');
  }
  syncAppHeight();
  window.addEventListener('resize', syncAppHeight);
  window.addEventListener('pageshow', syncAppHeight);

  // ---- On-screen keyboard ----
  // iOS lays the keyboard over the page without making the page any smaller, so a sheet docked to the bottom
  // ends up behind it. Only visualViewport tells what is left to see; the CSS keeps sheets inside that part.
  const isTyping = () => !!document.activeElement?.matches('input:not([type="checkbox"]):not([type="range"]), textarea');
  function syncKeyboard() {
    const view = window.visualViewport;
    if (!view) return;
    const root = document.documentElement;
    // The smaller gaps are browser bars, or iOS 26 leaving the view a little short after the keyboard closes.
    const open = isTyping() && Math.abs(view.scale - 1) < 0.01 && root.clientHeight - view.height > 120;
    const opened = open && !root.classList.contains('keyboard-open');
    root.classList.toggle('keyboard-open', open);
    if (!open) return;
    root.style.setProperty('--visible-top', view.offsetTop + 'px');
    root.style.setProperty('--visible-bottom', view.offsetTop + view.height + 'px');
    if (opened) document.activeElement.scrollIntoView({ block: 'nearest' });
  }
  // iOS can report the old offset while the keyboard is still moving (WebKit bug 237851), so look again later.
  const syncKeyboardSoon = () => [0, 100, 350].forEach((ms) => setTimeout(syncKeyboard, ms));
  window.visualViewport?.addEventListener('resize', syncKeyboardSoon);
  window.visualViewport?.addEventListener('scroll', syncKeyboard);
  document.addEventListener('focusin', syncKeyboardSoon);
  document.addEventListener('focusout', () => setTimeout(() => {
    syncKeyboard();
    // iOS can leave the page shifted up after the keyboard closes. Going from one field to the next also ends up
    // here, and moving the page back then would hide the field iOS has just brought into view.
    if (!isTyping()) window.scrollTo(0, 0);
  }, 50));

  // ---- API Helper ----
  async function apiFetch(url, opts = {}) {
    const headers = Object.assign({ 'Content-Type': 'application/json' }, opts.headers || {});
    if (state.token) headers.Authorization = 'Bearer ' + state.token;
    const res = await fetch(state.computerUrl + url, Object.assign({}, opts, { headers }));
    if (res.status === 401) {
      state.token = '';
      saveComputer(state.computerUrl, { token: '' });
      showPairScreen(isStandalone()
        ? T('配對已失效，請輸入遊戲 F4 視窗中的 6 碼配對碼', 'Pairing expired. Enter the 6-character code from the F4 window in the game.')
        : T('請輸入遊戲 F4 視窗中的 6 碼配對碼', 'Enter the 6-character pairing code from the F4 window in the game.'));
      throw new Error('Unauthorized');
    }
    state.lastConnectedOk = true;
    return res.json();
  }

  async function sendCommand(payload, silentToast = false) {
    const body = Object.assign({
      requestId: newRequestId(),
      characterName: state.snapshot?.characterName || '',
      clientTimestampMs: Date.now(),
    }, payload);
    try {
      const data = await postCommand(JSON.stringify(body));
      if (data.snapshot) applySnapshot(data.snapshot, true);
      if (!data.ok) {
        showToast(data.error || T('操作失敗', 'Action failed'), true);
        return false;
      }
      // A longer notice needs longer to read.
      if (!silentToast && data.message) showToast(data.message, false, data.message.length > 20 ? 5000 : undefined);
      if (!data.snapshot) await refreshAll(true);
      // The open tab's lists are not in the snapshot. Not awaited: the result is already on screen.
      if (state.tab === 'skills' || state.tab === 'hub') fetchTabData(state.tab);
      return data.data || true;
    } catch (e) {
      if (e.message !== 'Unauthorized') showToast(T('連線中斷，請先確認操作是否已生效', 'Connection lost. Check whether the action took effect.'), true);
      return false;
    }
  }

  // Shows the tap was received at once, then the real state as soon as the game answers.
  async function sendSkillCommand(recId, payload) {
    const pending = { recId, stopping: payload.action === 'stop' };
    state.pendingSkill = pending;
    renderCurrentTab(true);
    try {
      await sendCommand(payload);
    } finally {
      if (state.pendingSkill === pending) state.pendingSkill = null;
      renderCurrentTab(true);
    }
  }

  // crypto.randomUUID needs HTTPS, which the LAN address does not have.
  function newRequestId() {
    return Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, '0')).join('');
  }

  // Resends the same request id when the response is lost; the server never runs an id twice.
  async function postCommand(json) {
    for (let attempt = 1; ; attempt++) {
      try {
        return await apiFetch(`/api/command?window=${state.gainsWindow}`, { method: 'POST', body: json });
      } catch (e) {
        if (e.message === 'Unauthorized' || attempt >= 3) throw e;
        await new Promise(r => setTimeout(r, 1000 * attempt));
      }
    }
  }

  // ---- Pairing & iOS Standalone Ticket Bootstrap ----
  function showPairScreen(desc) {
    document.getElementById('app-shell').classList.add('hidden');
    document.getElementById('pair-screen').classList.remove('hidden');
    if (desc) document.getElementById('pair-desc').textContent = desc;
    const several = otherComputers().length > 0;
    const back = document.getElementById('pair-back');
    back.classList.toggle('hidden', !several);
    back.textContent = T('選擇其他設備', 'Choose another device');
    const which = document.getElementById('pair-computer');
    which.classList.toggle('hidden', !several);
    which.textContent = computerLabel(allComputers().find((c) => c.url === state.computerUrl) || { url: '' });
  }

  function showAppShell() {
    document.getElementById('pair-screen').classList.add('hidden');
    document.getElementById('app-shell').classList.remove('hidden');
  }

  async function tryBootstrapAuth() {
    const params = new URLSearchParams(location.search);
    const pwaTicket = params.get('pwa_ticket');
    const pairCode = params.get('pair');

    // iOS opens the Home Screen app with the same ticket every time, but it works only once.
    if (pwaTicket && pwaTicket !== localStorage.getItem(STORAGE_TICKET)) {
      try {
        const res = await fetch('/api/auth/pwa-exchange', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ ticket: pwaTicket }),
          signal: AbortSignal.timeout?.(5000),
        });
        const data = await res.json();
        localStorage.setItem(STORAGE_TICKET, pwaTicket);
        if (data.ok && data.token) {
          state.token = data.token;
          saveComputer('', { token: state.token });
        }
      } catch { }
    }
    if (pwaTicket) history.replaceState(null, '', '/');

    if (pairCode) {
      const ok = await submitPairCode(pairCode);
      history.replaceState(null, '', '/');
      if (ok) return true;
    }

    if (otherComputers().length > 0) {
      const computer = await chooseComputer();
      state.computerUrl = computer.url;
      state.token = computer.token;
    }

    if (state.token) {
      showAppShell();
      return true;
    }

    showPairScreen(isStandalone()
      ? T('此主畫面 App 尚未配對，請輸入遊戲 F4 視窗中的 6 碼配對碼', 'Enter the 6-character code from the F4 window in the game to pair this app.')
      : T('請輸入遊戲 F4 視窗中的 6 碼配對碼', 'Enter the 6-character pairing code from the F4 window in the game.'));
    return false;
  }

  async function submitPairCode(code) {
    const errEl = document.getElementById('pair-error');
    errEl.textContent = '';
    try {
      const res = await fetch(state.computerUrl + '/api/auth/pair', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ code: (code || '').trim().toUpperCase(), label: isStandalone() ? 'Home Screen App' : 'Mobile Browser' }),
      });
      const data = await res.json();
      if (!data.ok || !data.token) {
        errEl.textContent = data.error || T('配對碼無效或已過期', 'Invalid or expired code.');
        return false;
      }
      state.token = data.token;
      saveComputer(state.computerUrl, { token: state.token });
      showAppShell();
      await refreshAll(true);
      return true;
    } catch {
      errEl.textContent = T('無法連線到遊戲伺服器', 'Cannot reach game server.');
      return false;
    }
  }

  document.getElementById('pair-form').addEventListener('submit', (e) => {
    e.preventDefault();
    submitPairCode(document.getElementById('pair-code-input').value);
  });

  document.getElementById('pair-back').addEventListener('click', () => reopen('choose'));

  // ---- Choosing and adding computers ----
  const COMPUTER_ICON = '<svg viewBox="0 0 24 24" class="nav-svg" aria-hidden="true"><path d="M4 4.500h16v11H4zM9 19.500h6M12 15.500v4"/></svg>';
  const computerLabel = (c) => c.name || (c.url ? new URL(c.url).hostname.split('.')[0] : T('目前的設備', 'This device'));
  // Another computer can be reached only between Tailscale HTTPS addresses (see CrossComputerOrigin on the server).
  const tailnet = () => {
    const parts = location.hostname.split('.');
    return location.protocol === 'https:' && parts.length === 4 && location.hostname.endsWith('.ts.net') ? parts.slice(1).join('.') : '';
  };

  // Restarts the page, so nothing of the previous computer stays on screen.
  function reopen(what) {
    sessionStorage.setItem(SESSION_OPEN, what);
    location.reload();
  }

  // ---- Keeping the page as new as the mod ----
  // The page may come from another computer than the one in use, or from before the mod was updated.
  const [PAGE_VERSION, PAGE_ID] = document.querySelector('meta[name="m2r-page"]').content.split(' ');
  function compareVersions(a, b) {
    const [x, y] = [a, b].map((v) => String(v).split('.').map(Number));
    for (let i = 0; i < 3; i++) if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) - (y[i] || 0);
    return 0;
  }
  // Mods from before pageId existed are older than this page, whatever their version says.
  const isModOutdated = (s) => !s.pageId || compareVersions(s.serverVersion, PAGE_VERSION) < 0;

  async function checkPage(snap) {
    if (snap.pageId === PAGE_ID || isModOutdated(snap) || state.changingPage) return;
    if (sessionStorage.getItem(SESSION_PAGE) === snap.pageId) return; // Tried already: never reload in a loop.
    if (isTyping() || !document.getElementById('modal-backdrop').classList.contains('hidden')) return;
    state.changingPage = true;
    const worker = navigator.serviceWorker?.controller;
    // Without the copy on the phone, reloading gets the page from the computer itself.
    const ready = worker ? await new Promise((resolve) => {
      const { port1, port2 } = new MessageChannel();
      port1.onmessage = (e) => resolve(e.data);
      setTimeout(() => resolve(false), 20000);
      worker.postMessage({ copyPageFrom: state.computerUrl }, [port2]);
    }) : !state.computerUrl;
    if (ready) {
      sessionStorage.setItem(SESSION_PAGE, snap.pageId);
      reopen('stay:' + state.computerUrl);
      return;
    }
    setTimeout(() => { state.changingPage = false; }, 60000); // Then try again.
  }

  async function pingComputer(c) {
    try {
      const res = await fetch(c.url + '/api/ping', {
        headers: { Authorization: 'Bearer ' + c.token },
        signal: AbortSignal.timeout?.(4000),
      });
      // With the game closed, Tailscale answers for it with an error.
      return res.status === 401 ? 'unpaired' : res.ok ? 'on' : 'off';
    } catch {
      return 'off';
    }
  }

  // Shows the list and resolves with the computer to use. When only one is on there is nothing to choose, so it
  // opens by itself, unless the player came here to choose.
  function chooseComputer() {
    const wanted = sessionStorage.getItem(SESSION_OPEN);
    sessionStorage.removeItem(SESSION_OPEN);
    const computers = allComputers();
    const same = wanted?.startsWith('stay:') && computers.find((c) => 'stay:' + c.url === wanted);
    if (same) return Promise.resolve(same);

    const screen = document.getElementById('computer-screen');
    const list = document.getElementById('computer-list');
    const status = computers.map(() => 'checking');
    document.getElementById('computer-title').textContent = T('選擇設備', 'Choose a device');
    const LABELS = {
      checking: ['warn', T('檢查中', 'Checking')],
      on: ['ok', T('可連線', 'Online')],
      unpaired: ['warn', T('需要重新配對', 'Pair again')],
      off: ['err', T('沒有回應', 'No answer')],
    };

    return new Promise((resolve) => {
      let done = false;
      let timer = 0;
      const pick = (i) => {
        if (done) return;
        done = true;
        clearTimeout(timer);
        screen.classList.add('hidden');
        resolve(computers[i]);
      };
      const render = () => {
        patchHtml(list, computers.map((c, i) => `
          <button type="button" class="computer-row" data-computer="${i}" ${status[i] === 'off' ? 'disabled' : ''}>
            ${COMPUTER_ICON}
            <span class="computer-name">${esc(computerLabel(c))}</span>
            <span class="computer-status"><span class="status-dot ${LABELS[status[i]][0]}"></span>${LABELS[status[i]][1]}</span>
          </button>`).join(''));
        list.querySelectorAll('[data-computer]').forEach((b) => on(b, 'click', () => pick(Number(b.dataset.computer))));
        // Both answers mean the game is running there. Steam keeps one cloud save for all of them.
        const conflict = status.filter((s) => s === 'on' || s === 'unpaired').length > 1;
        const hint = document.getElementById('computer-hint');
        hint.classList.toggle('is-warning', conflict);
        hint.textContent = conflict
          ? T('遊戲同時在不同設備上執行，Steam 雲端存檔可能衝突。請只保留要使用的設備，關閉其他設備上的遊戲。', 'The game is running on more than one device, so the Steam cloud save may conflict. Close it on every device except the one you use.')
          : status.every((s) => s === 'off')
            ? T('請確認遊戲已開啟，且手機的 Tailscale 已連線。會自動重試。', 'Check that the game is running and Tailscale is connected on this phone. Retrying automatically.')
            : '';
      };
      const check = async () => {
        await Promise.all(computers.map(async (c, i) => {
          status[i] = await pingComputer(c);
          if (!done) render();
        }));
        if (done) return;
        const answering = status.flatMap((s, i) => (s === 'off' ? [] : [i]));
        if (answering.length === 1 && wanted !== 'choose') pick(answering[0]);
        else timer = setTimeout(check, 3000);
      };
      render();
      screen.classList.remove('hidden');
      check();
    });
  }

  function computersCardHtml() {
    const title = `<div class="row" style="gap:8px">${COMPUTER_ICON}<strong>${T('我的設備', 'My Devices')}</strong></div>`;
    if (!tailnet()) {
      return `
        <div class="card">
          ${title}
          <div class="small muted" style="margin:6px 0 10px">${T('把所有執行遊戲的設備放進同一個主畫面 App，開啟時選擇要連線的設備。', 'Keep every device that runs the game in one Home Screen app and choose one when it opens.')}</div>
          <button type="button" class="pill-btn full" id="computers-setup-btn">${T('查看設定方式', 'How to Set Up')}</button>
        </div>`;
    }
    const several = otherComputers().length > 0;
    return `
      <div class="card">
        ${title}
        <div style="margin:4px 0 12px">${allComputers().map((c, i) => `
          <div class="computer-line">
            <span class="computer-name">${esc(computerLabel(c))}</span>
            ${several && c.url === state.computerUrl ? `<span class="computer-status"><span class="status-dot ${state.lastConnectedOk ? 'ok' : 'err'}"></span>${T('使用中', 'In use')}</span>` : ''}
            <button type="button" class="pill-btn sm" data-edit-computer="${i}">${T('編輯', 'Edit')}</button>
          </div>`).join('')}
        </div>
        <div class="row" style="gap:8px">
          ${several ? `<button type="button" class="pill-btn grow" id="computer-switch-btn">${T('切換設備', 'Switch Device')}</button>` : ''}
          <button type="button" class="pill-btn grow" id="computer-add-btn">${T('加入設備', 'Add Device')}</button>
        </div>
      </div>`;
  }

  function wireComputersCard() {
    const wire = (id, handler) => {
      const el = document.getElementById(id);
      if (el) on(el, 'click', handler);
    };
    wire('computers-setup-btn', openComputersSetup);
    wire('computer-switch-btn', () => reopen('choose'));
    wire('computer-add-btn', openAddComputer);
    document.querySelectorAll('[data-edit-computer]').forEach((b) =>
      on(b, 'click', () => openEditComputer(allComputers()[Number(b.dataset.editComputer)])));
  }

  function openComputersSetup() {
    openModal(T('所有設備共用一個 App', 'All Devices in One App'), `
      <ol style="margin:0;padding-left:18px;line-height:1.8">
        <li>${T('所有執行遊戲的設備都安裝 Tailscale 與這一版模組，手機也要安裝 Tailscale。', 'Install Tailscale and this version of the mod on every device that runs the game, and Tailscale on this phone.')}</li>
        <li>${T('在這些設備的命令提示字元分別執行一次：', 'Run this once in Command Prompt on each of those devices:')}
          <div><code class="command">tailscale serve --bg ${esc(location.port || '17842')}</code></div>
          ${T('第一次會給一個網址，請打開它同意啟用 HTTPS。設備的 Tailscale 名稱會列入公開的憑證紀錄。', 'The first time it gives a link where you allow HTTPS. The device\'s Tailscale name then appears in the public certificate log.')}</li>
        <li>${T('用 Safari 開啟它顯示的 https://….ts.net 網址，配對後從「更多」加入主畫面。', 'Open the https://….ts.net address it shows in Safari, pair, then add it to the Home Screen from More.')}</li>
        <li>${T('從新的主畫面 App 進入「更多」→「加入設備」。', 'In the new Home Screen app, open More, then Add Device.')}</li>
      </ol>`);
  }

  function openAddComputer() {
    openModal(T('加入設備', 'Add Device'), `
      <label class="field">${T('設備的 Tailscale 名稱', 'Tailscale name of the device')}
        <input id="computer-host" class="field-input" type="text" autocomplete="off" autocapitalize="none" spellcheck="false" placeholder="laptop" />
      </label>
      <label class="field">${T('配對碼（在遊戲中按 F4 查看）', 'Pairing code (press F4 in the game)')}
        <input id="computer-code" class="field-input" type="text" maxlength="6" autocomplete="off" autocapitalize="characters" spellcheck="false" placeholder="XXXXXX" />
      </label>
      <p id="computer-error" class="pair-error" style="text-align:left"></p>`,
      `<button type="button" class="pill-btn go full" id="computer-save">${T('加入', 'Add')}</button>`);
    const button = document.getElementById('computer-save');
    button.addEventListener('click', async () => {
      const showError = (text) => { document.getElementById('computer-error').textContent = text; };
      const typed = document.getElementById('computer-host').value.trim().toLowerCase().replace(/^https?:\/\//, '').replace(/[/:].*$/, '');
      const host = typed.includes('.') ? typed : `${typed}.${tailnet()}`;
      if (!/^[a-z0-9-]+$/.test(host.split('.')[0]) || !host.endsWith('.' + tailnet())) {
        return showError(T('請輸入同一個 Tailscale 網路中的設備名稱。', 'Enter the name of a device in the same Tailscale network.'));
      }
      if (host === location.hostname) return showError(T('這就是目前的設備。', 'That is this device.'));
      button.disabled = true;
      showError('');
      const url = 'https://' + host;
      try {
        const res = await fetch(url + '/api/auth/pair', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ code: document.getElementById('computer-code').value.trim().toUpperCase(), label: 'Home Screen App' }),
          signal: AbortSignal.timeout?.(10000),
        });
        const data = await res.json();
        if (!data.ok || !data.token) return showError(T('配對碼無效或已過期', 'Invalid or expired code.'));
        const known = otherComputers().find((c) => c.url === url);
        saveComputer(url, { token: data.token, name: known?.name || data.computerName || '' });
        closeModal();
        renderMore();
        showToast(T('已加入設備', 'Device added'), false);
      } catch {
        showError(T('連不到這個設備。請確認遊戲已開啟、模組是同一版，且已執行過 tailscale serve 指令。', 'Cannot reach it. Check that the game is running there with the same mod version, and that the tailscale serve command was run.'));
      } finally {
        button.disabled = false;
      }
    });
  }

  function openEditComputer(computer) {
    openModal(T('編輯設備', 'Edit Device'), `
      <label class="field">${T('顯示名稱', 'Name')}
        <input id="computer-name" class="field-input" type="text" maxlength="24" autocomplete="off" value="${esc(computerLabel(computer))}" />
      </label>`,
      `${computer.url ? `<button type="button" class="pill-btn danger grow" id="computer-remove">${T('移除', 'Remove')}</button>` : ''}
       <button type="button" class="pill-btn go grow" id="computer-save">${T('儲存', 'Save')}</button>`);
    document.getElementById('computer-save').addEventListener('click', () => {
      const name = document.getElementById('computer-name').value.trim();
      if (name) saveComputer(computer.url, { name });
      closeModal();
      renderMore();
    });
    document.getElementById('computer-remove')?.addEventListener('click', () => {
      localStorage.setItem(STORAGE_COMPUTERS, JSON.stringify(otherComputers().filter((c) => c.url !== computer.url)));
      if (computer.url === state.computerUrl) return reopen('choose');
      closeModal();
      renderMore();
    });
  }

  // ---- Modal Helper ----
  function openModal(title, bodyHtml, footerHtml = '') {
    document.getElementById('modal-title').textContent = title;
    document.getElementById('modal-body').innerHTML = bodyHtml;
    document.getElementById('modal-footer').innerHTML = footerHtml;
    document.getElementById('modal-backdrop').classList.remove('hidden');
  }
  function closeModal() {
    document.getElementById('modal-backdrop').classList.add('hidden');
  }
  document.getElementById('modal-close').addEventListener('click', closeModal);
  document.getElementById('modal-backdrop').addEventListener('click', (e) => {
    if (e.target.id === 'modal-backdrop') closeModal();
  });

  // ---- Dropdown menu (attached to the button that opened it) ----
  function openDropdown(anchor, title, bodyHtml) {
    const box = document.getElementById('dropdown');
    const layer = document.getElementById('dropdown-layer');
    box.setAttribute('aria-label', title);
    box.innerHTML = `<div class="dropdown-title">${esc(title)}</div>${bodyHtml}`;
    layer.classList.remove('hidden');
    box.scrollTop = 0;

    const group = anchor.closest('.eat-group') || anchor;
    const card = (anchor.closest('.card') || group).getBoundingClientRect();
    const rect = group.getBoundingClientRect();
    const layerRect = layer.getBoundingClientRect();
    const nav = document.getElementById('bottom-nav').getBoundingClientRect();
    // What a menu opening upwards must stay below: the floating skill tabs, or else the title until the page covers it.
    const topEdge = document.querySelector('.tab-panel:not(.hidden) .skill-bar')?.getBoundingClientRect().bottom
      ?? Math.max(document.getElementById('main-content').getBoundingClientRect().top, document.querySelector('.status-cover').getBoundingClientRect().bottom);
    const gap = 6;
    const below = nav.top - rect.bottom - gap * 2;
    const above = rect.top - topEdge - gap * 2;
    const openUp = below < Math.min(box.scrollHeight, 260) && above > below;
    box.style.left = card.left + 'px';
    box.style.width = card.width + 'px';
    box.style.maxHeight = Math.max(120, openUp ? above : below) + 'px';
    box.style.top = openUp ? 'auto' : rect.bottom + gap + 'px';
    box.style.bottom = openUp ? layerRect.bottom - rect.top + gap + 'px' : 'auto';
  }
  function closeDropdown() {
    document.getElementById('dropdown-layer').classList.add('hidden');
  }
  // The layer covers the page, so a tap that closes the menu cannot also press "eat" underneath.
  document.getElementById('dropdown-layer').addEventListener('click', (e) => {
    if (e.target.id === 'dropdown-layer') closeDropdown();
  });
  window.addEventListener('resize', closeDropdown);

  // ---- Header title & navigation ----
  function getHeaderTitle() {
    if (state.tab === 'overview') return T('總覽', 'Overview');
    if (state.tab === 'skills') return T('技能', 'Skills');
    if (state.tab === 'combat') return T('戰鬥', 'Combat');
    if (state.tab === 'hub') {
      if (state.hubSub === 'bank') return T('倉庫', 'Bank');
      if (state.hubSub === 'shop') return T('商店', 'Shop');
      if (state.hubSub === 'quests') return T('任務', 'Quests');
      if (state.hubSub === 'completion') return T('完成度', 'Completion');
      return T('總管', 'Hub');
    }
    return T('更多', 'More');
  }

  function updateHeader() {
    document.getElementById('header-title').textContent = getHeaderTitle();
    const status = connectionStatus();
    document.getElementById('status-dot').className = 'status-dot ' + status[0];
    document.getElementById('header-status-text').textContent = status[2];
    document.getElementById('header-char').textContent = state.snapshot?.characterName || 'Melvor2';
    if (state.snapshot) floatStatusChange(status);
  }

  function switchTab(tab) {
    const changed = tab !== state.tab;
    if (changed) state.openDetails.clear();
    state.tab = tab;
    document.querySelectorAll('.nav-btn').forEach((btn) => {
      btn.classList.toggle('is-active', btn.dataset.tab === tab);
    });
    document.querySelectorAll('.tab-panel').forEach((panel) => {
      panel.classList.toggle('hidden', panel.id !== 'tab-' + tab);
    });
    updateHeader();
    renderCurrentTab(true);
    // Another tab starts with its title in view. Pressing the current one again goes back up to the title.
    if (changed) mainScroll.scrollTop = 0;
    else mainScroll.scrollTo({ top: 0, behavior: 'smooth' });
    fetchTabData(tab);
  }

  document.querySelectorAll('.nav-btn').forEach((btn) => {
    btn.addEventListener('click', () => switchTab(btn.dataset.tab));
  });

  const alertLink = (a) => (/^https:/.test(a.url || '')
    ? `<a class="pill-btn sm" href="${esc(a.url)}" target="_blank" rel="noopener">${T('查看', 'View')}</a>` : '');

  // ---- Data Fetching ----
  async function fetchTabData(tab) {
    if (!state.token) return;
    const key = tab === 'skills' ? 'skills' : tab === 'hub' ? state.hubSub : '';
    if (!key) return;
    const seq = ++state.tabFetchSeq;
    try {
      const data = await apiFetch('/api/' + key);
      // Never let a slow old answer replace a newer one.
      if (seq < state.tabAppliedSeq) return;
      state.tabAppliedSeq = seq;
      state[key] = data;
      renderCurrentTab(false);
    } catch { }
  }

  async function refreshAll(forceRender = false) {
    if (!state.token) return;
    try {
      const snap = await apiFetch(`/api/snapshot?window=${state.gainsWindow}`, { signal: AbortSignal.timeout?.(8000) });
      // While the game catches up after the PC wakes, the answer is an error, not a snapshot. Keep the last one on screen.
      if (!snap.serverTimeMs) throw new Error('No snapshot');
      applySnapshot(snap, forceRender);
    } catch (e) {
      if (e.message !== 'Unauthorized') {
        state.lastConnectedOk = false;
        updateHeader();
      }
    }
  }

  // One poll at a time: on a slow link, polls used to pile up and take the connections a command needs.
  async function pollSnapshot() {
    if (!state.token || state.snapshotPolling) return;
    state.snapshotPolling = true;
    try { await refreshAll(false); } finally { state.snapshotPolling = false; }
  }

  function applySnapshot(snap, forceRender) {
    // A poll sent before a command can arrive after the command's own snapshot and would undo it on screen.
    // (A large step back is the PC clock being corrected, not an old answer.)
    const age = (state.snapshot?.serverTimeMs || 0) - (snap.serverTimeMs || 0);
    if (age > 0 && age < 30000) return;
    if (state.snapshot && state.snapshot.extraContentLevel !== snap.extraContentLevel) state.bank = null; // Sorted differently per level.
    state.snapshot = snap;
    if (snap.locale && snap.locale !== state.locale) {
      state.locale = snap.locale;
      localStorage.setItem(STORAGE_LOCALE, snap.locale);
    }
    if (snap.computerName && !allComputers().find((c) => c.url === state.computerUrl)?.name) {
      saveComputer(state.computerUrl, { name: snap.computerName });
    }
    state.gainsWindow = snap.gains?.windowMinutes || state.gainsWindow;

    const key = (snap.alerts || []).map((a) => a.id).join(',');
    if (state.soundEnabled && key && key !== state.lastAlertKey && snap.alerts.some((a) => a.severity === 'danger')) {
      try { navigator.vibrate?.([120, 60, 120]); } catch { }
    }
    state.lastAlertKey = key;
    checkPage(snap);

    updateHeader();
    if (forceRender || !state.isScrolling) {
      renderCurrentTab(forceRender);
    } else {
      // Lightweight live numeric patching during scroll so scrollTop never jumps!
      patchLiveNumbers();
    }
  }

  // How much of this mod's own content is wanted on top of the game's: 0 none, 1 information, 2 features too.
  const EXTRA_INFO = 1, EXTRA_FEATURES = 2;
  const showsExtra = (level) => (state.snapshot?.extraContentLevel ?? 0) >= level;

  // ---- Helper HTML fragments ----
  // Shown under the item name: one line per material, then how many are owned.
  // Materials show icon and name together, so they can be told apart with or without reading the language.
  // On the right: how many items the materials make or, when they are not enough for one go, what is left of each.
  // Without the mod's own information it is how many of each material are owned, in the game's green or red.
  function renderRecipeCountLines(info, canLabel = T('可做', 'Can make')) {
    if (!info) return '';
    const ings = info.ingredients || [];
    const short = ings.some((i) => i.insufficient);
    const rows = ings.map((i, n) => {
      let right = '';
      if (!showsExtra(EXTRA_INFO)) {
        right = `<span class="need-right ${i.insufficient ? 'short' : 'enough'}">${T('持有', 'Owned')} ${fmt(i.available)}</span>`;
      } else if (short) {
        right = `<span class="need-right ${i.insufficient ? 'short' : ''}">${T('剩', 'Left')} ${fmt(i.available)}</span>`;
      } else if (n === ings.length - 1 && info.craftableItems != null) {
        right = `<span class="need-right">${canLabel} <strong>${fmt(info.craftableItems)}</strong></span>`;
      }
      return `<span class="need-label">${n === 0 ? T('需要', 'Needs') : ''}</span>${imgTag(i.iconUrl, 'game-icon xs')}
        <span class="need-body"><span>${esc(i.name)} <strong>×${fmt(i.required)}</strong></span>${right}</span>`;
    }).join('');
    const supply = info.equippedSupplyLabel
      ? `<div>${esc(info.equippedSupplyLabel)}: ${fmt(info.equippedSupplyCount)}</div>` : '';
    return `<div class="recipe-info">${rows ? `<div class="need-grid">${rows}</div>` : ''}${supply}${info.owned == null ? '' : `<div>${T('持有', 'Owned')} ${fmt(info.owned)}</div>`}</div>`;
  }

  // ---- Fishing: catch chances, priority fish and bait ----
  // Rare finds go down to 0.006%, so small chances keep two digits instead of rounding to 0.
  function fmtChance(chance) {
    const pct = chance * 100;
    if (pct <= 0) return '0%';
    return (pct >= 1 ? Math.round(pct * 10) / 10 : Number(pct.toPrecision(2))) + '%';
  }

  function renderFishingSpot(rec) {
    const spot = rec.fishing;
    // The game lists how likely it is to catch any fish, and then how the fish share that chance.
    const anyFish = spot.fish.reduce((sum, f) => sum + f.chance, 0);
    const ownChances = showsExtra(EXTRA_INFO);
    const fish = ownChances || !anyFish ? spot.fish : spot.fish.map((f) => ({ ...f, chance: f.chance / anyFish }));
    const rows = (label, items, cls = '') => items.map((i, n) =>
      `<span class="need-label">${n === 0 ? label : ''}</span>${imgTag(i.iconUrl, 'game-icon xs')}
        <span class="need-body ${cls}"><span>${esc(i.name)}</span><strong class="need-right">${fmtChance(i.chance)}</strong></span>`).join('');
    return `<div class="recipe-info">
      <div class="need-grid">${ownChances ? '' : `<span class="need-label"></span><span></span><span class="need-body"><span>${T('釣到魚的機率', 'Chance to catch fish')}</span><strong class="need-right">${fmtChance(anyFish)}</strong></span>`}${rows(T('漁獲', 'Fish'), fish)}${rows(T('垃圾', 'Junk'), spot.junk ? [spot.junk] : [])}${rows(T('特殊物品', 'Special'), spot.specials, 'special')}</div>
      <div>${T('持有', 'Owned')} ${fmt(rec.itemInfo?.owned)}</div>
    </div>`;
  }

  function renderPicker(attr, label, item, qty, locked, none = T('無', 'None')) {
    return `<button type="button" class="picker" ${attr} aria-haspopup="true">
      <span class="picker-label">${label}</span>
      ${item?.iconUrl ? imgTag(item.iconUrl, 'game-icon sm') : ''}
      <span class="picker-value ${item ? '' : 'muted'}">${item ? esc(item.name) : none}</span>
      ${qty == null ? '' : `<span class="picker-qty ${qty > 0 ? '' : 'red'}">×${fmt(qty)}</span>`}
      ${locked ? '🔒' : CARET_ICON}
    </button>`;
  }

  function renderPriorityPicker(rec) {
    const spot = rec.fishing;
    return renderPicker(`data-fish-priority="${esc(rec.id)}"`, T('優先順序魚類', 'Priority'),
      spot.fish.find((f) => f.id === spot.priorityItemId), null, !spot.priorityUnlocked);
  }

  function renderBaitPicker(bait) {
    const item = bait.options.find((o) => o.id === bait.selectedItemId);
    return renderPicker('data-fish-bait="1"', T('誘餌', 'Bait'), item, item?.quantity, false);
  }

  // Shows the choice at once. The list fetched after the command brings the new chances, or the old choice if it failed.
  async function sendFishingChoice(payload, apply) {
    closeDropdown();
    apply();
    renderSkills(true);
    if (!await sendCommand(payload)) fetchTabData('skills');
  }

  function fishingOption(item, selected, note, right, disabled = false) {
    return `<button type="button" class="dropdown-item ${selected ? 'is-selected' : ''}" data-pick="${esc(item?.id || '')}" ${disabled ? 'disabled' : ''}>
      ${item?.iconUrl ? imgTag(item.iconUrl) : ''}
      <span class="grow"><span class="bold">${item ? esc(item.name) : T('無', 'None')}</span>${note ? `<span class="tiny muted dropdown-note">${esc(note)}</span>` : ''}</span>
      ${right ? `<span class="eat-stats">${right}</span>` : ''}
    </button>`;
  }

  function wireFishingOptions(onPick) {
    document.querySelectorAll('#dropdown [data-pick]').forEach((b) => b.addEventListener('click', () => onPick(b.dataset.pick)));
  }

  function findRecipe(id) {
    for (const s of state.skills?.skills || [])
      for (const c of s.categories || [])
        for (const sub of c.subcategories || [])
          for (const rec of sub.recipes || [])
            if (rec.id === id) return rec;
    return null;
  }

  function openPriorityMenu(anchor) {
    const recipeId = anchor.dataset.fishPriority;
    const spot = findRecipe(recipeId)?.fishing;
    if (!spot) return;
    if (!spot.priorityUnlocked) {
      openDropdown(anchor, T('選擇優先順序魚類', 'Select Priority Fish'), `<div class="lock-conditions dropdown-empty">🔒 ${esc(spot.priorityConditions.join(' · '))}</div>`);
      return;
    }
    openDropdown(anchor, T('選擇優先順序魚類', 'Select Priority Fish'),
      fishingOption(null, !spot.priorityItemId) +
      spot.fish.map((f) => fishingOption(f, f.id === spot.priorityItemId, '', showsExtra(EXTRA_INFO) ? fmtChance(f.chance) : '')).join(''));
    wireFishingOptions((itemId) => sendFishingChoice({ action: 'fishing_priority', recipeId, itemId }, () => {
      const rec = findRecipe(recipeId);
      if (rec?.fishing) rec.fishing.priorityItemId = itemId || null;
    }));
  }

  function openBaitMenu(anchor) {
    const fishing = () => state.skills?.skills.find((s) => s.bait);
    const bait = fishing()?.bait;
    if (!bait) return;
    openDropdown(anchor, T('選擇誘餌', 'Select Bait'),
      fishingOption(null, !bait.selectedItemId) +
      bait.options.map((o) => fishingOption(o, o.id === bait.selectedItemId, (o.effects || []).join(' · '), `×${fmt(o.quantity)}`, o.quantity < 1)).join(''));
    wireFishingOptions((itemId) => sendFishingChoice({ action: 'fishing_bait', itemId }, () => {
      const skill = fishing();
      if (skill) skill.bait.selectedItemId = itemId || null;
    }));
  }

  // ---- Hunting: every animal keeps its own trap ----
  const traplessOption = () => ({ id: '', name: T('無陷阱狩獵', 'Trapless Hunting') });

  function renderTrapPicker(rec, traps) {
    const trapless = rec.trap.trapless?.isEnabled;
    const item = trapless ? traplessOption() : traps.find((t) => t.id === rec.trap.selectedItemId);
    return renderPicker(`data-hunt-trap="${esc(rec.id)}"`, T('陷阱', 'Trap'), item, item?.quantity, false);
  }

  function openTrapMenu(anchor) {
    const recipeId = anchor.dataset.huntTrap;
    const trap = findRecipe(recipeId)?.trap;
    if (!trap) return;
    const traps = state.skills.skills.find((s) => s.traps?.length)?.traps || [];
    const trapless = trap.trapless;
    openDropdown(anchor, T('選擇陷阱', 'Select Trap'),
      trap.optionIds.map((id) => traps.find((t) => t.id === id)).filter(Boolean).map((o) =>
        fishingOption(o, !trapless?.isEnabled && o.id === trap.selectedItemId, (o.effects || []).join(' · '), `×${fmt(o.quantity)}`, o.quantity < 1)).join('') +
      (trapless ? fishingOption(traplessOption(), trapless.isEnabled,
        (trapless.isUnlocked ? trapless.effects : trapless.unlockConditions).join(' · '), trapless.isUnlocked ? '' : '🔒', !trapless.isUnlocked) : ''));
    wireFishingOptions((itemId) => sendFishingChoice({ action: 'hunting_trap', recipeId, itemId }, () => {
      const rec = findRecipe(recipeId);
      if (!rec?.trap) return;
      if (itemId) rec.trap.selectedItemId = itemId;
      if (rec.trap.trapless) rec.trap.trapless.isEnabled = !itemId;
      // Only traps in the bank can be chosen, so the hunt can start now.
      rec.canStart = true;
      rec.blockedReason = null;
    }));
  }

  // ---- Agility and Astrology: what a run gives, what holds it back, and how far the next unlock is ----
  const fmtSec = (sec) => (sec >= 60 ? fmtTime(sec) : `${sec >= 10 ? Math.round(sec * 10) / 10 : Math.round(sec * 100) / 100}${T(' 秒', 's')}`);
  const fmtXp = (xp) => (xp < 100 ? String(Math.round(xp * 10) / 10) : fmt(xp));
  // Same limits as the game: green is certain, red is below half.
  const chanceColor = (chance) => (chance >= 1 ? 'green' : chance < 0.5 ? 'red' : 'amber');
  // Rounding up to 100% would look certain when it is not.
  const fmtSuccess = (chance) => (chance < 1 && chance >= 0.999 ? '99.9%' : fmtChance(chance));

  function renderStatStrip(cells) {
    return `<div class="stat-strip">${cells.map(([label, value, cls = '']) =>
      `<div><span>${label}</span><strong class="${cls}">${value}</strong></div>`).join('')}</div>`;
  }

  // Courses and constellations always show these numbers, and a locked card has none.
  const hasDetails = (rec) => !rec.isLocked && !!rec.details && !rec.agility && !rec.constellation;

  // The drawer under a card. Icons, order and number formats follow the game's own skill screens. Where the game
  // uses words instead of an icon, so does this. The last number is the mod's own average.
  function renderDetails(rec) {
    const d = rec.details;
    const icons = state.skills?.statIcons || {};
    const range = (min, max, f) => (max > min ? `${f(min)}–${f(max)}` : f(min));
    const xp = (n) => fmt(Math.floor(n));
    const seconds = (min, max) => `${range(min, max, (n) => n.toFixed(2))}s`;
    const cells = [];
    const add = (label, icon, value, showLabel = false, cls = '') => cells.push(`<span class="drawer-stat ${cls}" title="${label}">${
      showLabel || !icon ? `<span class="drawer-label">${label}</span>` : ''}${icon ? imgTag(icon, 'game-icon xs') : ''}<strong>${value}</strong></span>`);
    if (d.sellPrice != null) add(T('售價', 'Sells for'), d.sellIconUrl, fmt(d.sellPrice));
    if (d.treeHealth != null) add(T('樹木生命值', 'Tree health'), icons.health, fmt(d.treeHealth));
    if (d.breakChance != null) add(T('碎裂機率', 'Break chance'), icons.breakChance, fmtChance(d.breakChance));
    if (d.successChance != null) add(T('成功機率', 'Success'), null, fmtSuccess(d.successChance));
    if (d.stages != null) add(T('進度條', 'Stages'), null, fmt(d.stages));
    add(T('經驗', 'XP'), icons.xp, `+${range(d.xp, d.maxXp, xp)}`);
    if (d.steps != null) add(T('製作步驟', 'Steps'), icons.steps, fmt(d.steps));
    const hunting = d.trapSeconds != null;
    add(hunting ? T('追蹤', 'Tracking') : T('間隔', 'Interval'), icons.interval,
      seconds(d.intervalSeconds, d.maxIntervalSeconds) + (d.batchSize > 1 ? ` ×${d.batchSize}` : ''), hunting);
    if (hunting) add(T('誘捕', 'Trapping'), icons.interval, seconds(d.trapSeconds, d.maxTrapSeconds), true);
    if (showsExtra(EXTRA_INFO) && d.xpPerSecond != null) add(T('XP/秒', 'XP/s'), null, `+${fmtRate(d.xpPerSecond)}`, true, 'is-extra');
    return `<div class="card-drawer" data-key="drawer:${esc(rec.id)}">${cells.join('')}${d.loot?.length ? renderLoot(d.loot) : ''}</div>`;
  }

  // Two decimals, and more for very small chances, as the game writes them.
  const fmtLootChance = (chance) => `${Number((chance * 100).toFixed(chance >= 0.001 || chance <= 0 ? 2 : chance >= 0.0001 ? 3 : 4))}%`;

  // What a theft can give, as in the game's rewards window: how likely each table gives something, and under it how
  // its items share that chance. Common and rare stand side by side.
  function renderLoot(loot) {
    const labels = { common: T('普通', 'Common'), rare: T('稀有', 'Rare'), completion: T('完成獎勵', 'Reward') };
    const item = (i, chance) => `<div class="loot-item">${imgTag(i.iconUrl, 'game-icon sm')}<div class="loot-name">${esc(i.name)}</div>
      <div class="loot-numbers"><span>×${dropQuantity(i)}</span><strong>${fmtLootChance(chance)}</strong></div></div>`;
    return `<div class="drawer-loot">${loot.map((table) => `<div class="loot-table ${table.kind}">${table.kind === 'currency' ? table.drops.map((i) => item(i, table.chance)).join('')
      : `<div class="loot-head"><span>${labels[table.kind]}</span>${table.kind === 'completion' ? '' : `<strong>${fmtLootChance(table.chance)}</strong>`}</div>${table.drops.map((i) => item(i, i.chance)).join('')}`}</div>`).join('')}</div>`;
  }

  function renderAmountRows(label, items, right = () => '') {
    return items.map((i, n) => `<span class="need-label">${n === 0 ? label : ''}</span>${imgTag(i.iconUrl, 'game-icon xs')}
      <span class="need-body"><span>${esc(i.name)}${i.quantity > 1 ? ` <strong>×${fmt(i.quantity)}</strong>` : ''}</span>${right(i)}</span>`).join('');
  }

  function renderCourse(rec) {
    const course = rec.agility;
    const path = course.paths.find((p) => p.id === course.selectedPathId);
    const picker = renderPicker(`data-agility-path="${esc(rec.id)}"`, T('路徑', 'Path'), path, null, false, T('請選擇', 'Choose'));
    if (!path) return picker;

    const running = course.paths.find((p) => p.id === course.runningPathId);
    const right = (html) => `<strong class="need-right">${html}</strong>`;
    const techniques = course.techniques.map((t, n) => `<span class="need-label">${n === 0 ? T('障礙', 'Obstacles') : ''}</span>
      ${t.iconUrl ? imgTag(t.iconUrl, 'game-icon xs') : t.isTrap ? `<span class="trap-icon">${WARN_ICON}</span>` : '<span></span>'}
      <span class="need-body"><span>${esc(t.name)}${t.count > 1 ? ` ×${t.count}` : ''}${t.difficulty ? ` · ${T('等級', 'Lv')} <strong>${t.level}</strong>／${T('難度', 'difficulty')} ${t.difficulty}` : ''}</span>
        <strong class="need-right ${chanceColor(t.lowestChance)}">${fmtSuccess(t.lowestChance)}</strong></span>`).join('');
    const timed = course.timedRewards.map((r) =>
      renderAmountRows(T('限時獎勵', 'Timed'), r.items, () => right(`${T(`${fmtSec(r.withinSeconds)}內`, `within ${fmtSec(r.withinSeconds)}`)} ${fmtChance(r.chance)}`))).join('');
    const rows = techniques + renderAmountRows(T('完成獎勵', 'Reward'), course.rewards) + timed
      + renderAmountRows(T('額外獎勵', 'Finds'), course.finds, (i) => right(fmtChance(i.chance)));
    return renderStatStrip([
      [T('總成功機率', 'Success'), fmtSuccess(path.successChance), chanceColor(path.successChance)],
      [T('總間隔', 'Interval'), fmtSec(path.seconds)],
      [T('經驗', 'XP'), fmtXp(path.xp)],
      [T('失敗傷害', 'Fail damage'), path.maxDamage > 0 && path.successChance < 1 ? `${fmt(path.maxDamage)} HP` : '0', path.successChance < 1 && path.maxDamage >= course.playerHp ? 'red' : ''],
    ])
      + (showsExtra(EXTRA_INFO) && path.successChance < 1 && path.maxDamage >= course.playerHp ? `<div class="tiny red course-note">${T(`目前 HP ${fmt(course.playerHp)}，失敗一次就可能死亡`, `HP is ${fmt(course.playerHp)}: one fail can kill you`)}</div>` : '')
      + (rows ? `<div class="recipe-info"><div class="need-grid">${rows}</div></div>` : '')
      + (running && running !== path ? `<div class="tiny amber course-note">${T(`正在跑「${esc(running.name)}」，停止後再開始才會換路徑`, `Running "${esc(running.name)}". Stop and start again to switch.`)}</div>` : '')
      + picker;
  }

  // Words follow the game's own astrology screens, in both languages.
  const unlocksAvailable = (n) => T(`可解鎖${n}個`, `${n} Unlock${n === 1 ? '' : 's'} Available`);

  function renderConstellation(rec) {
    const c = rec.constellation;
    let next = '';
    if (c.nextNodeKnowledge != null) {
      const span = c.nextNodeKnowledge - c.previousNodeKnowledge;
      const pct = span > 0 ? Math.min(100, Math.max(0, ((c.knowledge - c.previousNodeKnowledge) / span) * 100)) : 0;
      next = `<div class="knowledge">
        <div class="row-between"><span>${T('目前知識', 'Current Knowledge')} <strong>${fmt(c.knowledge)}</strong></span><span>${T('下次解鎖需要達到', 'Next unlock at')} <strong>${fmt(c.nextNodeKnowledge)}</strong></span></div>
        <div class="prog-track"><div class="prog-fill" style="width:${pct}%"></div></div>
      </div>`;
    } else {
      next = `<div class="knowledge">${T('目前知識', 'Current Knowledge')} <strong>${fmt(c.knowledge)}</strong></div>`;
    }
    // A major node opens after a set number of minor ones. Nothing to wait for while one can be unlocked already.
    const nextMajor = c.minorNodesUntilMajor && !(c.majorNodes.available > 0)
      ? `<div class="row-between"><span>${T('下一個主要節點', 'Next major node')}</span><span>${T('次要節點', 'Minor nodes')} <strong>${c.minorNodes.unlocked}</strong> / ${c.minorNodes.unlocked + c.minorNodesUntilMajor}</span></div>` : '';
    return renderStatStrip([
      [T('每次', 'Per study'), fmtSec(rec.intervalSeconds)],
      [T('經驗', 'XP'), fmtXp(c.xp)],
      [T('知識', 'Knowledge'), `+${fmtXp(c.knowledgePerStudy)}`],
    ]) + `<div class="recipe-info">${next}
      ${nextMajor}
      ${c.skills.length ? `<div class="ing-line"><span>${T('增益', 'Buffs')}</span>${c.skills.map((s) => `<span class="ing-chip">${imgTag(s.iconUrl, 'game-icon xs')}${esc(s.name)}</span>`).join('')}</div>` : ''}
    </div>${renderNodes(rec)}`;
  }

  // The two buttons show the progress and open their list: a tap opens it, another tap closes it. The bonuses are
  // read when opened, and again when a node was unlocked.
  function renderNodes(rec) {
    const c = rec.constellation;
    const open = state.openNodes[rec.id];
    if (open) loadNodes(rec);
    const tab = (id, label, n) => `<button type="button" class="seg-btn ${open?.tab === id ? 'is-active' : ''}" data-node-tab="${id}" data-node-rec="${esc(rec.id)}" aria-expanded="${open?.tab === id}">
        ${label} ${n.unlocked}/${n.total}${CARET_ICON}${n.available > 0 ? `<span class="node-badge ${n.canUnlock ? '' : 'is-waiting'}" role="img" aria-label="${unlocksAvailable(n.available)}">${n.available}</span>` : ''}</button>`;
    const tabs = `<div class="seg-bar">${tab('major', T('主要節點', 'Major nodes'), c.majorNodes)}${tab('minor', T('次要節點', 'Minor nodes'), c.minorNodes)}</div>`;
    if (!open) return `<div class="node-panel">${tabs}</div>`;

    const minor = open.tab === 'minor';
    const data = open.data;
    const list = !data ? `<div class="muted tiny">${T('載入中...', 'Loading...')}</div>`
      : (minor && data.perMinorNodeEffects.length
        ? `<div class="node-extra tiny"><span class="muted">${T('每解鎖一個次要節點獲得的額外加成：', 'Additional bonuses per Minor Node unlocked:')}</span> <span>${esc(data.perMinorNodeEffects.join(' · '))}</span></div>` : '')
        + groupNodes(minor ? data.minorNodes : data.majorNodes).map((g) => renderNodeGroup(rec, g)).join('');
    return `<div class="node-panel is-open">${tabs}${list}</div>`;
  }

  // Minor nodes come in runs with the same bonus, so each bonus is written once.
  function groupNodes(nodes) {
    const groups = new Map();
    for (const n of nodes) {
      const key = JSON.stringify([n.effects, n.description]);
      if (!groups.has(key)) groups.set(key, []);
      groups.get(key).push(n);
    }
    return [...groups.values()];
  }

  // Every node has one line of the same height: its name, and what it is waiting for.
  function renderNodeGroup(rec, nodes) {
    const [first] = nodes;
    const rows = nodes.map((n) => `<div class="node-row ${n.isUnlocked ? 'is-unlocked' : ''}"><span class="node-name">${esc(n.name)}</span>${
      n.isUnlocked ? `<span class="green">✓ ${T('已解鎖', 'Unlocked')}</span>`
        : n.canUnlock ? `<button type="button" class="pill-btn sm go" data-node-unlock="${esc(n.id)}" data-node-rec="${esc(rec.id)}" aria-label="${T('解鎖', 'Unlock')} ${esc(n.name)}">${T('解鎖', 'Unlock')}</button>`
        : `<span class="node-needs">${n.unlockConditions.length ? `🔒 ${esc(n.unlockConditions.join(' · '))}` : T('未解鎖', 'Locked')}</span>`}</div>`).join('');
    const bonus = first.effects.map((e) => `<div class="node-effect">${esc(e)}</div>`).join('')
      + (first.description ? `<div class="tiny node-desc">${esc(first.description)}</div>` : '');
    return `<div class="node-item ${nodes.some((n) => n.isUnlocked) ? 'has-unlocked' : ''}">${nodes.length === 1 ? rows + bonus : bonus + rows}</div>`;
  }

  async function loadNodes(rec) {
    const open = state.openNodes[rec.id];
    const { minorNodes: a, majorNodes: b } = rec.constellation;
    const version = [a.unlocked, b.unlocked, a.canUnlock, b.canUnlock].join('/');
    if (open.version === version) return;
    open.version = version;
    try {
      open.data = await apiFetch(`/api/astrology/nodes?id=${encodeURIComponent(rec.id)}`);
      if (state.tab === 'skills') renderSkills(true);
    } catch {
      setTimeout(() => { open.version = ''; }, 3000); // The next refresh of the list tries again.
    }
  }

  // The game unlocks at once, but a phone is easy to tap by mistake.
  function openNodeUnlock(recId, nodeId) {
    const rec = findRecipe(recId);
    const data = state.openNodes[recId]?.data;
    if (!rec || !data) return;
    const minor = data.minorNodes.some((n) => n.id === nodeId);
    const node = (minor ? data.minorNodes : data.majorNodes).find((n) => n.id === nodeId);
    if (!node) return;
    const left = (minor ? rec.constellation.minorNodes : rec.constellation.majorNodes).available;
    // The bonuses are on the card right behind this window, so it only names the node.
    openModal(minor ? T('解鎖次要節點', 'Unlock minor node') : T('解鎖主要節點', 'Unlock major node'), `
      <div class="row-between"><strong class="grow">${esc(node.name)}</strong><span class="small muted">${esc(rec.name)}</span></div>`,
    `<button type="button" class="pill-btn grow" id="node-cancel">${T('取消', 'Cancel')}</button><button type="button" class="pill-btn go grow" id="node-ok" ${left > 0 ? '' : 'disabled'}>${T('解鎖', 'Unlock')}</button>`);
    on(document.getElementById('node-cancel'), 'click', closeModal);
    on(document.getElementById('node-ok'), 'click', async () => {
      closeModal();
      if (await sendCommand({ action: 'astrology_unlock', recipeId: recId, itemId: nodeId })) return;
      // What was on screen may be out of date: read the nodes again.
      if (state.openNodes[recId]) state.openNodes[recId].version = '';
      fetchTabData('skills');
    });
  }

  function toggleNodes(button) {
    const { nodeRec: id, nodeTab: tab } = button.dataset;
    if (state.openNodes[id]?.tab === tab) delete state.openNodes[id];
    else state.openNodes[id] = { data: null, version: '', ...state.openNodes[id], tab };
    renderSkills(true);
  }

  function renderAstrologyBonus(bonus) {
    return `<div class="card" data-key="astrology-bonus">
      <div class="recipe-row">
        <div class="row grow"><span class="icon-tile md">${imgTag(bonus.iconUrl)}</span><div class="grow">
          <div class="bold">${esc(bonus.name)}</div>
          <div class="recipe-info">${bonus.effects.map((e) => `<div class="effect">${esc(e)}</div>`).join('')}
            <div>${T('剩餘總次數', 'Total Charges Left')} <strong>${fmt(bonus.chargesLeft)}</strong></div>
          </div>
        </div></div>
        ${bonus.isActivated ? `<span class="tiny green blocked-note">${T('已啟用', 'Activated')}</span>`
          : `<button type="button" class="pill-btn sm go" data-astro-activate="${esc(bonus.id)}">${T('啟用', 'Activate')}</button>`}
      </div>
    </div>`;
  }

  function openPathMenu(anchor) {
    const recipeId = anchor.dataset.agilityPath;
    const find = () => findRecipe(recipeId)?.agility;
    const course = find();
    if (!course) return;
    openDropdown(anchor, T('選擇路徑', 'Choose a path'), course.paths.map((p) => fishingOption(p, p.id === course.selectedPathId,
      `${fmtSec(p.seconds)} · ${fmtXp(p.xp)} XP`, `<span class="${chanceColor(p.successChance)}">${T('成功', 'Success')} ${fmtSuccess(p.successChance)}</span>`)).join(''));
    // The rest of the card depends on the path, so it changes with the list fetched after the command.
    wireFishingOptions((itemId) => sendFishingChoice({ action: 'agility_path', recipeId, itemId }, () => {}));
  }

  const SKULL_ICON = '<svg viewBox="0 0 16 16" aria-hidden="true"><path fill="currentColor" fill-rule="evenodd" d="M8 1a6 6 0 0 0-6 6c0 2.1 1 3.6 2.5 4.5V14a1 1 0 0 0 1 1h5a1 1 0 0 0 1-1v-2.5C13 10.6 14 9.1 14 7a6 6 0 0 0-6-6ZM5.5 6a1.6 1.6 0 1 1 0 3.2 1.6 1.6 0 0 1 0-3.2Zm5 0a1.6 1.6 0 1 1 0 3.2 1.6 1.6 0 0 1 0-3.2ZM8 9.5l1 1.8H7Z"/></svg>';
  const FOOD_ICON = '<svg viewBox="0 0 16 16" aria-hidden="true"><path fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" d="M3 1.5v3.5a2 2 0 0 0 4 0V1.5M5 1.5v13M12.5 14.5v-13c-2 1-2.8 3.5-2.8 7h2.8"/></svg>';

  // Kill line (biggest enemy hit) and auto-eat line on the player's bar, each with an icon and number above it.
  // Positions are worked out in CSS so they hold at any width: labels stay inside the bar and are pushed apart
  // when the lines are close. On a tie the kill line goes on the left.
  function renderHpMarkers(c) {
    const max = Math.max(1, c.playerMaxHp);
    const marks = [
      { cls: 'kill', hp: c.enemyMaxHitInclCrit, icon: SKULL_ICON, name: showsExtra(EXTRA_INFO) ? T('敵人傷害上限（含爆擊）', 'Enemy max hit (with crits)') : T('敵人傷害上限', 'Enemy max hit') },
      { cls: 'eat', hp: c.autoEatThresholdHp, icon: FOOD_ICON, name: T('自動進食門檻', 'Auto-eat threshold') },
    ].filter((m) => m.hp > 0).sort((x, y) => x.hp - y.hp); // Stable sort keeps kill first on a tie.
    if (marks.length === 0) return { labels: '', lines: '' };

    const gap = 6;
    for (const m of marks) {
      m.pct = Math.min(100, (m.hp / max) * 100);
      m.text = fmt(m.hp);
      m.width = `(16px + ${m.text.length}ch)`;
    }
    const [l, r] = marks;
    l.line = `min(${l.pct}%, 100% - ${r ? 5 : 2}px)`;
    if (!r) {
      l.left = `max(0px, min(${l.pct}% - ${l.width} / 2, 100% - ${l.width}))`;
    } else {
      const both = `(${l.width} + ${gap}px + ${r.width})`;
      const mid = `${(l.pct + r.pct) / 2}%`;
      l.left = `max(0px, min(${l.pct}% - ${l.width} / 2, ${mid} - ${both} / 2, 100% - ${both}))`;
      r.left = `max(${l.left} + ${l.width} + ${gap}px, min(max(${r.pct}% - ${r.width} / 2, ${mid} + ${both} / 2 - ${r.width}), 100% - ${r.width}))`;
      r.line = `min(max(${r.pct}%, ${l.line} + 3px), 100% - 2px)`;
    }
    const risky = c.isAutoEatRisky || c.canBeOneShot;
    return {
      labels: marks.map((m) => `<span class="hp-mark-label ${m.cls} ${m.cls === 'kill' && risky ? 'risky' : ''}" style="left:calc(${m.left});width:calc${m.width}" role="img" aria-label="${esc(m.name)} ${m.text}">${m.icon}${m.text}</span>`).join(''),
      lines: marks.map((m) => `<div class="hp-marker ${m.cls}" style="left:calc(${m.line})"></div>`).join(''),
    };
  }

  function renderDualHpBars(c) {
    return `<div data-live-hp>${renderHpBarsInner(c)}</div>`;
  }

  function renderHpBarsInner(c) {
    const ePct = c.isSpawning ? 0 : Math.max(0, Math.min(100, (c.enemyHp / Math.max(1, c.enemyMaxHp)) * 100));
    const enemyText = c.isSpawning ? T('正在生成……', 'Spawning...') : `${fmt(c.enemyHp)} / ${fmt(c.enemyMaxHp)}`;
    const enemyName = c.isSpawning ? T('敵人', 'Enemy') : (c.enemyName || T('敵人', 'Enemy'));
    return `
      <div class="hp-block">
        <div class="hp-head">
          <span class="muted hp-name">${esc([enemyName, c.isSpawning ? '' : c.stateLabel].filter(Boolean).join(' · '))}</span>
          <span class="hp-value">${esc(enemyText)}</span>
        </div>
        <div class="hp-bar"><div class="hp-track"><div class="hp-fill enemy" style="width:${ePct}%"></div></div></div>
        ${renderSlayerProgress(c)}
      </div>
      ${renderPlayerHp(c, T('我方', 'You'))}`;
  }

  // The drawer under the main fight card: both sides' numbers from the game's own combat screen, in its words and colours.
  // The mod sends a pairing or a resistance only when it changes something in this fight.
  const COMBAT_DRAWER = '@combat';
  function renderCombatDetails(d) {
    const pct = (n) => (n == null ? '-' : `${n}%`);
    const damage = (x) => (x.maxHit == null ? '-' : x.minHit < x.maxHit ? `${fmt(x.minHit)}–${fmt(x.maxHit)}` : fmt(x.maxHit));
    const row = (label, mine, theirs, mineCls = '', theirsCls = '') =>
      `<strong class="${mineCls}">${mine}</strong><span class="drawer-label">${label}</span><strong class="theirs ${theirsCls}">${theirs}</strong>`;
    const named = (icon, name) => `${icon ? imgTag(icon, 'game-icon xs') : ''}${esc(name)}`;
    const both = (label, f) => row(label, f(d.player), f(d.enemy));
    const side = (m, who) => (!m.advantage ? '' : m.advantage === who ? 'green' : 'red');
    return `<div class="card-drawer versus" data-key="drawer:combat">
      <span class="drawer-label">${T('我方', 'You')}</span><span></span><span class="drawer-label">${T('敵人', 'Enemy')}</span>
      ${both(T('命中機率', 'Chance to Hit'), (x) => pct(x.hitChance))}
      ${both(T('傷害', 'Damage'), damage)}
      ${both(T('回合間隔', 'Turn Interval'), (x) => `${x.turnSeconds.toFixed(2)}s`)}
      ${d.player.resistance != null || d.enemy.resistance != null ? both(T('抗性', 'Resistance'), (x) => pct(x.resistance)) : ''}
      ${d.matchups.map((m) => row(m.kind === 'element' ? T('元素', 'Element') : T('戰鬥風格', 'Combat Style'),
        named(m.playerIconUrl, m.playerName), named(m.enemyIconUrl, m.enemyName), side(m, 'player'), side(m, 'enemy'))
        + (m.effects.length ? `<span class="versus-effects">${m.effects.map((e) => `<span>${esc(e)}</span>`).join('')}</span>` : '')).join('')}
    </div>`;
  }

  // On the left only: a count at the right edge reads like another health value. Several masters can ask for the same
  // enemy, and one kill counts for each.
  function renderSlayerProgress(c) {
    if (!c.isFighting || !c.enemyId) return '';
    const tasks = (c.slayerMasters || []).filter((m) => !m.isLocked && m.taskEnemyId === c.enemyId);
    if (!tasks.length) return '';
    return `<div class="slayer-progress muted">${T('殺戮者', 'Slayer')} ${tasks.map((m) => `(${fmt(m.taskProgress)}/${fmt(m.taskLength)})`).join(' ')}</div>`;
  }

  function renderPlayerHp(c, name) {
    const pct = Math.max(0, Math.min(100, (c.playerHp / Math.max(1, c.playerMaxHp)) * 100));
    const marks = renderHpMarkers(c);
    return `
      <div class="hp-block">
        <div class="hp-head">
          <span class="muted hp-name">${name}</span>
          <span class="hp-value">${fmt(c.playerHp)} / ${fmt(c.playerMaxHp)}</span>
        </div>
        ${marks.labels ? `<div class="hp-mark-row">${marks.labels}</div>` : ''}
        <div class="hp-bar"><div class="hp-track"><div class="hp-fill player" style="width:${pct}%"></div></div>${marks.lines}</div>
      </div>`;
  }

  // ---- Shared cards above a skill's list: health with food, and the skill's own equipment ----
  // Health is the same as in combat and comes from the snapshot, so it moves every second.
  function renderSkillHp(food) {
    const c = state.snapshot?.combat;
    return c ? renderPlayerHp({ playerHp: c.playerHp, playerMaxHp: c.playerMaxHp, autoEatThresholdHp: food.autoEatHp }, T('生命值', 'Health')) : '';
  }

  function renderSkillFood(skill) {
    const food = skill.food;
    return `<div class="card skill-food">
      <div data-live-skill-hp="${esc(skill.id)}">${renderSkillHp(food)}</div>
      ${renderEatGroup(food.selected, skill.id)}
      ${food.selected?.quantity > 0 ? '' : `<div class="tiny amber course-note">${T('未選擇食物', 'No food selected')}</div>`}
    </div>`;
  }

  function renderSkillGear(skill) {
    const slots = skill.gear;
    const usable = slots.filter((g) => !g.isLocked);
    return `<button type="button" class="picker skill-gear" data-skill-gear="${esc(skill.id)}" aria-haspopup="true">
      <span class="picker-label">${T('裝備', 'Gear')}</span>
      <span class="gear-icons">${slots.map((g) => `<span class="gear-icon ${g.isEquipped ? '' : 'is-empty'}" role="img" aria-label="${esc(g.name)}">${g.isLocked ? '🔒' : imgTag(g.iconUrl, 'game-icon sm')}</span>${g.stackQuantity == null ? '' : `<span class="tiny gear-count">×${fmt(g.stackQuantity)}</span>`}`).join('')}</span>
      <span class="picker-qty">${usable.filter((g) => g.isEquipped).length}/${usable.length}</span>
      ${CARET_ICON}
    </button>`;
  }

  // Stays open after a change, so several slots can be filled in one go.
  async function openSkillGear(skillId) {
    const skill = state.skills?.skills.find((x) => x.id === skillId);
    const title = `${skill?.name || ''} · ${T('裝備', 'Gear')}`;
    openModal(title, `<div class="muted">${T('讀取中...', 'Loading...')}</div>`);
    const body = document.getElementById('modal-body');
    const load = async () => {
      const detail = await apiFetch(`/api/gear/skill?id=${encodeURIComponent(skillId)}`);
      // The player may have closed this or opened something else meanwhile.
      if (document.getElementById('modal-title').textContent !== title) return;
      body.innerHTML = (detail.slots || []).map((slot) => {
        if (slot.isLocked) return `<div class="section-label">🔒 ${esc(slot.slotName)}</div>${renderUnlockConditions(slot.unlockConditions)}`;
        const items = (slot.equipped ? renderGearCandidate(slot.equipped, slot.slotId) : '')
          + slot.candidates.map((x) => renderGearCandidate(x, slot.slotId, x.itemId === slot.equipped?.itemId)).join('');
        return `<div class="section-label">${esc(slot.slotName)}</div>${items || `<div class="tiny muted gear-none">${T('倉庫沒有適合的裝備', 'Nothing in the bank fits.')}</div>`}`;
      }).join('') || `<div class="muted">${T('沒有裝備欄位', 'No gear slots.')}</div>`;
      const act = (b, action, itemId) => {
        b.onclick = async () => {
          body.querySelectorAll('button').forEach((x) => { x.disabled = true; });
          await sendCommand({ action, skillId, slotId: b.dataset.gearSlotId, itemId });
          await load().catch(closeModal);
        };
      };
      body.querySelectorAll('[data-equip]').forEach((b) => act(b, 'skill_equip', b.dataset.equip));
      body.querySelectorAll('[data-unequip]').forEach((b) => act(b, 'skill_unequip', b.dataset.unequip));
    };
    try { await load(); } catch { closeModal(); }
  }

  const CARET_ICON = '<svg class="caret" viewBox="0 0 8 8" aria-hidden="true"><path d="M1 2.5h6L4 6Z" fill="currentColor"/></svg>';
  const BEST_ICON = '<svg viewBox="0 0 12 12" aria-hidden="true"><path fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" d="M2.500 6 6 2.500 9.500 6M2.500 10 6 6.500 9.500 10"/></svg>';
  const SWAP_ICON = '<svg viewBox="0 0 16 16" aria-hidden="true"><path fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" d="M2 5.5h11M10.5 3 13 5.5 10.5 8M14 10.5H3M5.5 8 3 10.5 5.5 13"/></svg>';
  const SLIDERS_ICON = '<svg viewBox="0 0 16 16" aria-hidden="true"><path fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" d="M2 5h5M11 5h3M2 11h2M8 11h6"/><circle cx="9" cy="5" r="1.8" fill="none" stroke="currentColor" stroke-width="1.6"/><circle cx="6" cy="11" r="1.8" fill="none" stroke="currentColor" stroke-width="1.6"/></svg>';

  const WARN_ICON = '<svg class="warn-icon" viewBox="0 0 16 16" aria-hidden="true"><path fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" d="M8 2 1.500 13.500h13ZM8 6.500v3.200M8 11.700v.05"/></svg>';

  // The game has no eating settings: every mode but the default is this mod's own and gets a warning sign.
  function modEatModeName(c) {
    const mode = c.autoEat?.mode;
    return mode === 'optimal' ? T('最佳化', 'Optimal') : mode === 'custom' ? T('自訂百分比', 'Custom %') : '';
  }

  // One button that eats the shown food, with two attached menus. Without food it opens the food menu instead.
  // Combat's food has no skill id. A skill has its own food, and only the game's own automatic eating.
  function renderEatGroup(food, skillId = '', extra = '') {
    const canEat = !!food && food.quantity > 0;
    const stats = food ? `×${fmt(food.quantity)} · +${fmt(food.healAmount)} HP` : '';
    const main = food
      ? `<span class="eat-name">${esc(food.name)}</span><span class="eat-stats">${stats}</span>`
      : `<span class="eat-name">${T('選擇食物', 'Select Food')}</span>`;
    const owner = `data-food-skill="${esc(skillId)}"`;
    const c = state.snapshot?.combat;
    const modded = c?.isNextFoodAutomatic || c?.stopsWithoutFood;
    return `<div class="eat-group">
          <button type="button" class="eat-main" ${owner} data-action="${canEat ? 'eat-once' : 'open-food-menu'}"
            aria-label="${canEat ? `${T('食用', 'Eat one')} ${esc(food.name)} ${stats}` : T('選擇食物', 'Select Food')}">${skillId && food?.iconUrl ? imgTag(food.iconUrl, 'game-icon sm') : ''}${main}</button>
          <button type="button" class="eat-side ${modded ? 'is-modded' : ''}" ${owner} data-action="open-food-menu" aria-haspopup="true" aria-label="${T('選擇食物', 'Select Food')}">${SWAP_ICON}${CARET_ICON}</button>
          ${extra}
        </div>`;
  }

  function renderEatControls(c) {
    const modMode = modEatModeName(c);
    const strategyLabel = T('進食策略', 'Eating strategy') + (modMode ? T(`：${modMode}（非遊戲原有功能）`, `: ${modMode} (not a game feature)`) : '');
    return `
      <div class="combat-actions">
        ${renderEatGroup(c.selectedFood, '', showsExtra(EXTRA_FEATURES) ? `<button type="button" class="eat-side ${modMode ? 'is-modded' : ''}" data-action="open-eat-menu" aria-haspopup="true" aria-label="${strategyLabel}">${SLIDERS_ICON}${CARET_ICON}</button>` : '')}
        <button type="button" class="pill-btn sm danger" data-action="stop">${T('逃離戰鬥', 'Flee')}</button>
      </div>`;
  }

  function patchLiveNumbers() {
    const acts = state.snapshot?.activeActivities || [];
    for (const act of acts) {
      if (act.kind !== 'skill') continue;
      document.querySelectorAll(`[data-live-act-prog="${CSS.escape(act.entityId)}"]`).forEach((el) => {
        el.style.width = `${Math.round((act.progress || 0) * 100)}%`;
      });
      document.querySelectorAll(`[data-live-act-xp="${CSS.escape(act.entityId)}"]`).forEach((el) => {
        el.style.width = `${Math.round((act.levelProgress || 0) * 100)}%`;
      });
    }
    const c = state.snapshot?.combat;
    if (!c) return;
    document.querySelectorAll('[data-live-hp]').forEach((el) => patchHtml(el, renderHpBarsInner(c)));
    document.querySelectorAll('[data-live-skill-hp]').forEach((el) => {
      const food = state.skills?.skills.find((s) => s.id === el.dataset.liveSkillHp)?.food;
      if (food) patchHtml(el, renderSkillHp(food));
    });
  }

  function renderCurrentTab(force) {
    if (state.tab === 'overview') renderOverview();
    else if (state.tab === 'skills') renderSkills(force);
    else if (state.tab === 'combat') renderCombat(force);
    else if (state.tab === 'hub') renderHub(force);
    else if (state.tab === 'more') renderMore();
  }

  // ---- TAB 1: 總覽 (Overview) ----
  function renderOverview() {
    const el = document.getElementById('tab-overview');
    const s = state.snapshot;
    if (!s) { patchHtml(el, `<div class="card muted">${T('載入中...', 'Loading...')}</div>`); return; }

    let html = '';
    if (isModOutdated(s)) {
      html += `<div class="card" style="padding:14px 16px">
        <strong class="amber">${T('請更新這個設備的模組', 'Update the mod on this device')}</strong>
        <div class="small muted" style="margin-top:2px">${T(`${esc(s.computerName)} 的模組（v${esc(s.serverVersion)}）比手機畫面（v${esc(PAGE_VERSION)}）舊，部分內容可能缺少或無法使用。`, `The mod on ${esc(s.computerName)} (v${esc(s.serverVersion)}) is older than this page (v${esc(PAGE_VERSION)}), so some content may be missing or not work.`)}</div>
      </div>`;
    }
    // Ready crops have their own place and button in the Farming part below.
    const alerts = (s.alerts || []).filter((a) => a.id !== 'crops_ready' || !s.farmingSummary?.isVisible);
    if (alerts.length > 0) {
      html += alerts.map((a) => `
        <div class="card" style="padding:14px 16px">
          <div class="row-between">
            <strong class="${a.severity === 'danger' ? 'red' : a.severity === 'warn' ? 'amber' : ''}">${esc(a.title)}</strong>
            ${a.actionCommand ? `<button type="button" class="pill-btn sm go" data-cmd="${esc(a.actionCommand)}">${T('全部收穫', 'Harvest All')}</button>`
              : a.actionTab ? `<button type="button" class="pill-btn sm" data-goto="${esc(a.actionTab)}">${T('前往', 'Open')}</button>` : alertLink(a)}
          </div>
          <div class="small muted" style="margin-top:2px">${esc(a.detail)}</div>
        </div>`).join('');
    }

    if (s.activeActivities.length === 0) {
      html += `<div class="card muted">${T('等待動作開始……', 'Waiting for action...')}</div>`;
    } else {
      for (const act of s.activeActivities) {
        if (act.kind === 'combat' && s.combat) {
          html += `<div class="card">
            <div class="row-between" style="margin-bottom:12px">
              <div class="row" style="gap:12px">
                <span class="icon-tile">${imgTag(s.combat.enemyIconUrl)}</span>
                <div>
                  <div class="hero-skill-title">${esc(s.combat.areaName || T('戰鬥', 'Combat'))}</div>
                  <div class="hero-target-sub">${esc(s.combat.isSpawning ? T('敵人', 'Enemy') : s.combat.enemyName || '')}</div>
                </div>
              </div>
              ${modEatModeName(s.combat) ? `<span class="tiny eat-mod-tag">${WARN_ICON}${modEatModeName(s.combat)}</span>` : ''}
            </div>
            ${renderDualHpBars(s.combat)}
            ${renderEatControls(s.combat)}
          </div>`;
        } else {
          const countHtml = renderRecipeCountLines(act.itemInfo);
          const atCap = act.isAtLevelCap || act.level >= (act.levelCap || 99);
          const xpText = atCap
            ? T('已滿級', 'Max')
            : T(`還差 ${fmt(act.xpToNext)} XP 升至 ${act.level + 1}`, `${fmt(act.xpToNext)} XP to ${act.level + 1}`);
          html += `<div class="card">
            <div class="row" style="gap:12px">
              <span class="icon-tile">${renderEntryIcon(act)}</span>
              <div class="grow">
                <div class="hero-skill-title">${esc(act.entityName)}</div>
                <div class="hero-target-sub">${esc(act.targetName || act.entityName)}</div>
              </div>
            </div>
            ${countHtml ? `<div style="margin-top:14px">${countHtml}</div>` : ''}
            <div style="margin-top:14px">
              <div class="row-between small" style="margin-bottom:6px">
                <span class="muted">${T('動作', 'Action')}</span>
                <span>${act.intervalSeconds > 0 ? `${Number(act.intervalSeconds.toFixed(2))} ${T('秒 / 次', 's each')}` : fmtTime(act.remainingSeconds)}</span>
              </div>
              <div class="prog-track"><div class="prog-fill" data-live-act-prog="${esc(act.entityId)}" style="width:${Math.round((act.progress || 0) * 100)}%"></div></div>
            </div>
            <div style="margin-top:12px">
              <div class="row-between small" style="margin-bottom:6px">
                <span class="muted">${T('等級', 'Level')} ${act.level}</span>
                <span>${xpText}</span>
              </div>
              <div class="prog-track thin"><div class="prog-fill" data-live-act-xp="${esc(act.entityId)}" style="width:${Math.round((act.levelProgress || 0) * 100)}%"></div></div>
            </div>
            <div class="hero-actions">
              <button type="button" class="hero-btn" data-change-skill="${esc(act.entityId)}">${T('切換', 'Change')}</button>
              <button type="button" class="hero-btn danger" data-action="stop">${T('停止', 'Stop')}</button>
            </div>
          </div>`;
        }
      }
    }

    html += renderPassiveSkills(s.farmingSummary, s.ranchingSummary);

    html += `<div class="card">
        <div class="summary-gold-main">${fmt(s.bankSummary.gold)} GP</div>
        <div class="small muted" style="margin-top:3px">${s.bankSummary.usedSlots} / ${s.bankSummary.maxSlots} ${T('倉庫空間', 'bank slots')}</div>
    </div>`;

    html += showsExtra(EXTRA_INFO) ? renderGains(s) : renderTracker(s.tracker);

    patchHtml(el, html);
    wireCommonButtons(el);
    el.querySelectorAll('[data-change-skill]').forEach((b) => {
      on(b, 'click', () => {
        state.selectedSkillId = b.dataset.changeSkill;
        state.selectedSkillCatId = '';
        switchTab('skills');
      });
    });
    wirePassiveButtons(el);
    const winBtn = document.getElementById('gains-win-btn');
    if (winBtn) on(winBtn, 'click', openGainsWindowModal);
  }

  // This mod's own count of what went into the bank.
  function renderGains(s) {
    const g = s.gains || { windowMinutes: 60, effectiveMinutes: 0, items: [] };
    return `<div class="card">
      <div class="row-between" style="margin-bottom:${g.items.length ? '10px' : '6px'}">
        <strong class="card-title">${T('產能', 'Gains')}</strong>
        <button type="button" class="pill-btn sm" id="gains-win-btn">${esc(formatGainsWindowLabel(g.windowMinutes))} ▾</button>
      </div>
      ${g.items.length === 0 ? `<div class="muted" style="margin-top:4px">${T('統計中...', 'Tracking...')}</div>`
        : g.items.map((it, idx) => `
          <div class="row-between" data-key="gain:${esc(it.itemId || it.name)}" style="padding:6px 0;${idx < g.items.length - 1 ? 'border-bottom:1px solid var(--border)' : ''}">
            <div class="row grow">${imgTag(it.iconUrl, 'game-icon sm')}<span class="grow">${esc(it.name)}</span></div>
            <div class="small" style="text-align:right"><span class="bold">+${fmt(it.gained)}</span> <span class="muted">(${fmt(it.perHour)}/hr)</span></div>
          </div>`).join('')}
    </div>`;
  }

  // The rates the game itself shows in its footer, for the period chosen there.
  function renderTracker(t) {
    if (!t) return '';
    const period = t.periodMinutes >= 60 ? T(`${t.periodMinutes / 60} 小時`, `${t.periodMinutes / 60}h`) : T(`${t.periodMinutes} 分鐘`, `${t.periodMinutes}m`);
    return `<div class="card">
      <div class="row-between" style="margin-bottom:${t.rates.length ? '10px' : '0'}">
        <strong class="card-title">${T('獲得的物品', 'Items gained')}</strong>
        <span class="small muted">${period}</span>
      </div>
      ${t.rates.map((it, idx) => `
        <div class="row-between" data-key="rate:${esc(it.id)}" style="padding:6px 0;${idx < t.rates.length - 1 ? 'border-bottom:1px solid var(--border)' : ''}">
          <div class="row grow">${imgTag(it.iconUrl, 'game-icon sm')}<span class="grow">${esc(it.name)}</span></div>
          <span class="small bold ${it.perHour < 0 ? 'red' : ''}">${it.perHour < 0 ? '−' : '+'}${fmtRate(Math.abs(it.perHour))}${T('/小時', '/hr')}</span>
        </div>`).join('')}
    </div>`;
  }
  const fmtRate = (n) => (n < 100 ? String(Math.round(n * 100) / 100) : fmt(n));

  // Farming and Ranching run by themselves next to the active action, so they share one card.
  function renderPassiveSkills(farm, ranch) {
    const rows = [];
    if (farm?.isVisible) rows.push(renderPassiveRow('farm', farm, T(`田地 ×${fmt(farm.totalPlots)}`, `${fmt(farm.totalPlots)} plots`), farmingStatus(farm)));
    if (ranch?.isVisible) rows.push(renderPassiveRow('ranch', ranch, T(`動物 ×${fmt(ranch.animalCount)}`, `${fmt(ranch.animalCount)} animals`), ranchingStatus(ranch)));
    return rows.length ? `<div class="card passive-card" data-key="passive-skills">${rows.join('')}</div>` : '';
  }

  function renderPassiveRow(key, skill, size, status) {
    const chip = skill.isLocked ? ['', `🔒 ${T('未解鎖', 'Locked')}`] : status.chip;
    return `<div class="passive-row" data-key="passive:${key}">
      <div class="row" style="gap:12px">
        <span class="icon-tile md">${imgTag(skill.iconUrl)}</span>
        <div class="grow">
          <div class="passive-name">${esc(skill.name)}</div>
          <div class="small muted">${skill.isLocked ? esc(skill.unlockConditions.join(' · ')) : `${T('等級', 'Level')} ${skill.level} · ${size}`}</div>
        </div>
        <span class="passive-chip ${chip[0]}">${chip[1]}</span>
      </div>
      ${skill.isLocked ? '' : status.body}
    </div>`;
  }

  const passiveStats = (stats) => `<div class="passive-stats">${stats.map(([label, value, cls]) =>
    `<div><div class="passive-value ${cls || ''}">${value}</div><div class="tiny muted">${label}</div></div>`).join('')}</div>`;
  const passiveNotes = (notes) => notes.map(([cls, text]) => `<div class="passive-note ${cls}">${text}</div>`).join('');
  // Feed can last for weeks, where hours alone are hard to read.
  const fmtLongTime = (sec) => (sec >= 172800 ? `${fmt(Math.floor(sec / 86400))}d ${Math.floor((sec % 86400) / 3600)}h` : fmtTime(sec));
  const pct = (v) => `${Math.floor((v || 0) * 100 + 1e-6)}%`;

  const LINE_ICON = (d) => `<svg viewBox="0 0 16 16" aria-hidden="true"><path fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" d="${d}"/></svg>`;
  const SPROUT_ICON = LINE_ICON('M8 14.5V7M8 9C8 5.5 5.5 4 2 4c0 3.500 2.500 5 6 5ZM8 7c0-3 2-5 6-5 0 3.500-2.500 5-6 5Z');
  const HEART_ICON = LINE_ICON('M8 13.500 2.800 8.300a3.200 3.200 0 0 1 4.600-4.500L8 4.400l.6-.6a3.200 3.200 0 0 1 4.600 4.500Z');
  const WRENCH_ICON = LINE_ICON('M10 6a3.700 3.700 0 0 0 4.300-4.300L12 4 10.500 2.500 8.200 4.200A3.700 3.700 0 0 0 7 7L2 12a1.400 1.400 0 0 0 2 2l5-5a3.700 3.700 0 0 0 5-3.500');
  const passiveButton = (action, tone, icon, label) =>
    `<button type="button" class="pill-btn passive-btn ${tone}" data-passive="${action}" ${state.pendingPassive ? 'disabled' : ''}>${icon}<span>${state.pendingPassive === action ? T('處理中…', 'Working…') : label}</span></button>`;
  const passiveActions = (buttons) => (buttons.length ? `<div class="passive-actions">${buttons.join('')}</div>` : '');

  function wirePassiveButtons(el) {
    el.querySelectorAll('[data-passive]').forEach((b) => on(b, 'click', () => {
      if (b.dataset.passive === 'ranch_repair_critical') openRepairConfirm();
      else sendPassiveCommand({ action: b.dataset.passive });
    }));
  }

  async function sendPassiveCommand(payload) {
    if (state.pendingPassive) return;
    state.pendingPassive = payload.action;
    renderCurrentTab(true);
    try {
      await sendCommand(payload);
    } finally {
      state.pendingPassive = '';
      renderCurrentTab(true);
    }
  }

  // Repairs spend resources, so show exactly what is repaired and what it takes before anything happens.
  function openRepairConfirm() {
    const plan = state.snapshot?.ranchingSummary?.criticalRepair;
    if (!plan) return;
    const body = `
      <div class="section-label">${T(`要修理的圍欄（${plan.enclosures.length}）`, `Enclosures to repair (${plan.enclosures.length})`)}</div>
      ${plan.enclosures.map((e) => `<div class="repair-line">
        <span class="grow"><strong>${esc(e.name)}</strong>${e.landName ? ` <span class="small muted">${esc(e.landName)}</span>` : ''}</span>
        <span><span class="${e.maintenance < 0.5 ? 'red' : 'amber'}">${pct(e.maintenance)}</span> <span class="muted">→</span> <span class="green">100%</span></span>
      </div>`).join('')}
      <div class="section-label">${T('總共花費', 'Total cost')}</div>
      ${plan.costs.map((c) => `<div class="repair-line">
        <span class="row grow">${imgTag(c.iconUrl, 'game-icon sm')}<span class="grow">${esc(c.name)}</span></span>
        <span class="repair-cost"><strong class="${c.insufficient ? 'red' : ''}">${fmtFull(c.required)}</strong><span class="tiny muted">${T('持有', 'Owned')} ${fmt(c.available)}</span></span>
      </div>`).join('')}
      ${plan.canAfford ? '' : `<div class="passive-note red">${T('資源不足，無法修理。', 'Not enough resources to repair.')}</div>`}`;
    openModal(T('修理圍欄', 'Repair enclosures'), body,
      `<button type="button" class="pill-btn grow" id="repair-cancel">${T('取消', 'Cancel')}</button><button type="button" class="pill-btn go grow" id="repair-ok" ${plan.canAfford ? '' : 'disabled'}>${T('確認修理', 'Repair')}</button>`);
    on(document.getElementById('repair-cancel'), 'click', closeModal);
    on(document.getElementById('repair-ok'), 'click', () => {
      closeModal();
      sendPassiveCommand({ action: 'ranch_repair_critical', planId: plan.planId });
    });
  }

  function farmingStatus(f) {
    const chip = f.readyCount > 0 ? ['green', T('可收穫', 'Ready')]
      : f.emptyCount > 0 ? ['amber', T('空', 'Empty')]
      : f.growingCount > 0 ? ['', T('生長中', 'Growing')]
      : f.bonusCount > 0 ? ['green', T('加成中', 'Giving bonus')]
      : ['', T('尚無田地', 'No plots')];
    if (f.totalPlots === 0) return { chip, body: '' };
    const stats = [
      [T('可收穫', 'Ready'), fmt(f.readyCount), f.readyCount > 0 ? 'green' : ''],
      [T('生長中', 'Growing'), fmt(f.growingCount)],
      [T('空', 'Empty'), fmt(f.emptyCount), f.emptyCount > 0 ? 'amber' : ''],
    ];
    if (f.bonusCount > 0) stats.push([T('加成中', 'Bonus'), fmt(f.bonusCount)]);
    const next = !f.nextCropName ? '' : `<div class="passive-next">
      <div class="row-between small">
        <span class="row grow">${imgTag(f.nextCropIconUrl, 'game-icon sm')}<span class="grow passive-crop">${esc(f.nextCropName)}</span></span>
        <span>${T(`${fmtTime(f.nextCropSeconds)} 後成熟`, `ready in ${fmtTime(f.nextCropSeconds)}`)}</span>
      </div>
      <div class="prog-track thin"><div class="prog-fill green" style="width:${Math.round(f.nextCropProgress * 100)}%"></div></div>
    </div>`;
    const notes = f.waterableCount > 0 ? [['', T(`可澆水的田地 ×${f.waterableCount}`, `${f.waterableCount} plots can be watered`)]] : [];
    const actions = f.readyCount > 0 && showsExtra(EXTRA_FEATURES) ? [passiveButton('farm_harvest_all', 'go', SPROUT_ICON, T('全部收穫', 'Harvest all'))] : [];
    return { chip, body: passiveStats(stats) + next + passiveNotes(notes) + passiveActions(actions) };
  }

  // On the Ranching page every enclosure has its own card with these numbers, so they are not repeated above the cards.
  function ranchingStatus(r, hasCards = false) {
    if (r.animalCount === 0) {
      return { chip: ['', r.enclosureCount > 0 ? T('尚無動物', 'No animals') : T('尚無圍欄', 'No enclosure')], body: '' };
    }
    const notes = [];
    const isCritical = r.issues.some((i) => i.kind === 'critical');
    if (r.isFeedShort) notes.push(['red', T('食物不夠下一餐', 'Not enough feed for the next meal')]);
    // Enclosures wear down together, so name the worst one and count the rest instead of listing them all.
    for (const kind of hasCards ? ['repair_best'] : ['hungry', 'critical', 'repair', 'repair_best', 'unhappy']) {
      const found = r.issues.filter((i) => i.kind === kind).sort((x, y) => x.value - y.value);
      if (!found.length) continue;
      const name = esc(found[0].name), value = pct(found[0].value), n = found.length;
      const zh = n > 1 ? `${name}與其他 ×${n - 1}` : name, en = n > 1 ? `${name} and ${n - 1} more` : name;
      const low = n > 1 ? '最低' : '', lowEn = n > 1 ? 'lowest ' : '';
      notes.push(kind === 'critical' ? ['red', T(`需要修理：${zh}，${low}完好度 ${value}`, `Critical wear: ${en}, ${lowEn}${value}`)]
        : kind === 'repair' ? ['amber', T(`需要修理：${zh}，${low}完好度 ${value}`, `Needs repair: ${en}, ${lowEn}${value}`)]
        : kind === 'repair_best' ? ['amber', T(`最划算的修理時機：${zh}，${low}完好度 ${value}，再降會減產`, `Best time to repair: ${en}, ${lowEn}${value}. Below this, output drops`)]
        : kind === 'hungry' ? ['red', T(`動物餓了：${zh}，${low}飽食度 ${value}`, `Hungry animals: ${en}, ${lowEn}${value} fed`)]
        : ['amber', T(`動物幸福度偏低：${zh}，${low}幸福度 ${value}`, `Unhappy animals: ${en}, ${lowEn}${value}`)]);
    }
    if (r.animalsWantingPets > 0) notes.push(['amber', T(`想讓你摸摸的動物 ×${fmt(r.animalsWantingPets)}`, `${fmt(r.animalsWantingPets)} animals want to be petted`)]);
    const chip = notes.length || r.requiresAttention ? [r.isFeedShort || isCritical ? 'red' : 'amber', T('需要照料', 'Needs care')] : ['green', T('不需照料', 'No care needed')];
    return {
      chip,
      body: passiveStats([
        ...(hasCards ? [] : [[T('最低幸福度', 'Lowest happiness'), pct(r.happiness), r.happiness <= 0.75 ? 'amber' : '']]),
        [T('下次生產', 'Next produce'), fmtTime(r.nextProductSeconds)],
        ...(showsExtra(EXTRA_INFO) ? [[T('食物可撐', 'Food lasts'), r.feedSeconds == null ? T('無', 'None') : fmtLongTime(r.feedSeconds), r.isFeedShort ? 'red' : '']] : []),
      ]) + passiveNotes(notes) + passiveActions([
        ...(r.animalsWantingPets > 0 ? [passiveButton('ranch_pet_all', 'go', HEART_ICON, T('撫摸所有動物', 'Pet all'))] : []),
        ...(r.criticalRepair ? [passiveButton('ranch_repair_critical', isCritical ? 'danger' : 'go', WRENCH_ICON, T('修理圍欄', 'Repair enclosures'))] : []),
      ]),
    };
  }

  function openGainsWindowModal() {
    const presets = [10, 30, 60, 240, 720, 1440];
    const body = `<div class="qty-quick-grid">${presets.map((m) =>
      `<button type="button" class="pill-btn ${state.gainsWindow === m ? 'on' : ''}" data-gwin="${m}">${m >= 60 ? (m / 60) + 'h' : m + 'm'}</button>`
    ).join('')}</div>
    <div class="row" style="margin-top:8px">
      <input id="custom-win-input" type="number" min="1" max="1440" value="${state.gainsWindow}" class="qty-input" />
      <button type="button" id="custom-win-apply" class="pill-btn go">${T('套用分鐘', 'Apply min')}</button>
    </div>
    <button type="button" id="modal-gains-reset" class="pill-btn full" style="margin-top:10px">${T('重新統計（歸零）', 'Reset Gains')}</button>`;
    openModal(T('產能統計時間範圍', 'Gains Time Window'), body);
    document.querySelectorAll('[data-gwin]').forEach((b) => {
      b.addEventListener('click', async () => {
        state.gainsWindow = Number(b.dataset.gwin);
        closeModal();
        await sendCommand({ action: 'gains_window', windowMinutes: state.gainsWindow }, true);
      });
    });
    document.getElementById('custom-win-apply').addEventListener('click', async () => {
      const m = Math.max(1, Math.min(1440, parseInt(document.getElementById('custom-win-input').value, 10) || 60));
      state.gainsWindow = m;
      closeModal();
      await sendCommand({ action: 'gains_window', windowMinutes: m }, true);
    });
    document.getElementById('modal-gains-reset').addEventListener('click', async () => {
      closeModal();
      await sendCommand({ action: 'gains_reset' });
    });
  }

  // ---- TAB 2: 技能 (Skills) ----
  // The recipe lists are large and fetched only every few seconds. What is running, its level and its
  // counts come with every snapshot, so take them from there instead of waiting for the next list.
  function syncSkillsWithSnapshot() {
    if (!state.skills || !state.snapshot?.hasActiveCharacter) return;
    const running = new Map((state.snapshot.activeActivities || [])
      .filter((a) => a.kind === 'skill').map((a) => [a.entityId, a]));
    for (const skill of state.skills.skills) {
      const act = running.get(skill.id);
      skill.isActive = !!act;
      if (skill.food && state.snapshot.combat) {
        // The skill list is up to 6 seconds old, and food may be eaten in between.
        const left = new Map(state.snapshot.combat.availableFoods.map((f) => [f.itemId, f.quantity]));
        for (const f of [skill.food.selected, ...skill.food.options]) if (f) f.quantity = left.get(f.itemId) || 0;
        // The mod may have taken the next food since.
        const chosen = state.snapshot.combat.skillFoodIds?.[skill.id];
        if (chosen && chosen !== skill.food.selected?.itemId) skill.food.selected = skill.food.options.find((f) => f.itemId === chosen) || skill.food.selected;
      }
      if (act) {
        skill.level = act.level;
        skill.progress = act.levelProgress;
        skill.xpToNext = act.xpToNext;
        skill.isAtLevelCap = act.isAtLevelCap;
      }
      for (const cat of skill.categories || []) {
        for (const sub of cat.subcategories || []) {
          for (const rec of sub.recipes || []) {
            rec.isActive = !!act && act.targetId === rec.id;
            // The trap menu on the card already names the trap and counts it.
            if (rec.isActive && act.itemInfo) rec.itemInfo = rec.trap ? { ...act.itemInfo, equippedSupplyLabel: null } : act.itemInfo;
          }
        }
      }
    }
  }

  // The chosen skill's tab opens up to show how far the next level is, so no separate level card is needed.
  function renderSkillTab(s, selected) {
    const label = `<span>${esc(s.name)} ${s.isLocked ? '🔒' : s.level}</span>`;
    if (!selected || s.isLocked) {
      return `<button type="button" class="h-tab ${selected ? 'is-active' : ''} ${s.isLocked ? 'is-locked' : ''}" data-key="skill:${esc(s.id)}" data-skill-id="${esc(s.id)}">
        ${imgTag(s.iconUrl, 'game-icon sm')}${label}
      </button>`;
    }
    const atCap = s.isAtLevelCap || s.level >= (s.levelCap || 99);
    return `<button type="button" class="h-tab is-active is-open" data-key="skill:${esc(s.id)}" data-skill-id="${esc(s.id)}">
        ${imgTag(s.iconUrl, 'game-icon sm')}<span class="tab-level">
          <span class="tab-level-head">${label}<span class="tab-xp">${atCap ? T('已滿級', 'Max') : T(`還差 ${fmt(s.xpToNext)} XP`, `${fmt(s.xpToNext)} XP left`)}</span></span>
          <span class="prog-track"><span class="prog-fill" style="width:${atCap ? 100 : Math.round((s.progress || 0) * 100)}%"></span></span>
        </span>
      </button>`;
  }

  // Same wording as the game's locked cards, one requirement per line.
  function renderUnlockConditions(conditions) {
    return `<div class="tiny muted">${T('解鎖要求：', 'Unlock requirements:')}</div>${conditions.map((c) => `<div class="lock-conditions">${esc(c)}</div>`).join('')}`;
  }

  // What the game hides keeps only a black shape, or a padlock where the game shows no picture at all.
  function renderEntryIcon(entry, cls = 'game-icon') {
    if (entry.isMasked && !entry.iconUrl) return `<span class="${cls} lock-icon">🔒</span>`;
    return entry.isSilhouette ? `<span class="silhouette">${imgTag(entry.iconUrl, cls)}</span>` : imgTag(entry.iconUrl, cls);
  }

  function renderLockedCard(name, conditions, button = '') {
    return `<div class="card is-locked ${button ? 'can-equip' : ''}"><div class="recipe-row"><div class="row grow"><span class="icon-tile md"><span class="game-icon lock-icon">🔒</span></span><div class="grow">
      <div class="bold">${esc(name)}</div>${renderUnlockConditions(conditions)}
    </div></div>${button}</div></div>`;
  }

  // Takes the place of the start button when the bank holds the gear that a locked entry or category still needs.
  function renderEquipRequired(entry, isCategory = false) {
    if (!entry.requiredGear || !showsExtra(EXTRA_FEATURES)) return '';
    const target = `${isCategory ? 'category' : 'recipe'}:${entry.id}`;
    return state.pendingSkill?.recId === target
      ? `<button type="button" class="pill-btn sm pending" disabled>${T('裝備中…', 'Equipping…')}</button>`
      : `<button type="button" class="pill-btn sm go" data-equip-required="${esc(target)}">${T('裝備', 'Equip')}</button>`;
  }

  function onEquipRequired(skill, target) {
    const cats = skill.categories || [];
    const isCategory = target.startsWith('category:');
    const id = target.slice(target.indexOf(':') + 1);
    const entry = isCategory ? cats.find((c) => c.id === id)
      : cats.flatMap((c) => c.subcategories || []).flatMap((s) => s.recipes || []).find((r) => r.id === id);
    const gear = entry?.requiredGear;
    if (!gear) return;
    const equip = async () => {
      const pending = { recId: target };
      state.pendingSkill = pending;
      renderCurrentTab(true);
      try {
        await sendCommand({ action: 'equip_required', skillId: skill.id, [isCategory ? 'categoryId' : 'recipeId']: id, planId: gear.planId });
        // Wait for the list, so the button turns into the start button without showing the old one again.
        await fetchTabData('skills');
      } finally {
        if (state.pendingSkill === pending) state.pendingSkill = null;
        renderCurrentTab(true);
      }
    };
    if (!gear.affectedAction) { equip(); return; }

    const item = (icon, name) => `<div class="row">${imgTag(icon, 'game-icon sm')}<span>${esc(name)}</span></div>`;
    const replaced = gear.items.filter((i) => i.replacedName);
    openModal(T('更換裝備', 'Change gear'), `
      <div class="section-label">${T('裝備', 'Equip')}</div>${gear.items.map((i) => item(i.iconUrl, i.name)).join('')}
      <div class="section-label">${T('將取代（會放回倉庫）', 'Will replace (goes back to the bank)')}</div>${replaced.map((i) => item(i.replacedIconUrl, i.replacedName)).join('')}
      <div class="small ${gear.stopsAction ? 'red' : 'amber'} equip-note">${gear.stopsAction
        ? T(`會停止目前的動作：${esc(gear.affectedAction)}`, `This stops the current action: ${esc(gear.affectedAction)}`)
        : T(`目前的動作會失去換下裝備的效果：${esc(gear.affectedAction)}`, `The current action loses the effects of the gear taken off: ${esc(gear.affectedAction)}`)}</div>`,
    `<button type="button" class="pill-btn grow" id="equip-cancel">${T('取消', 'Cancel')}</button><button type="button" class="pill-btn go grow" id="equip-ok">${T('裝備', 'Equip')}</button>`);
    on(document.getElementById('equip-cancel'), 'click', closeModal);
    on(document.getElementById('equip-ok'), 'click', () => { closeModal(); equip(); });
  }

  // Centres the chosen tab once per choice, so it never fights the user's own scrolling.
  function centerSkillTab(bar, skillId) {
    if (!bar || !bar.clientWidth || state.centeredSkillId === skillId) return;
    const tab = bar.querySelector('.is-active');
    if (!tab) return;
    const left = tab.offsetLeft - bar.offsetLeft - (bar.clientWidth - tab.offsetWidth) / 2;
    bar.scrollTo({ left, behavior: state.centeredSkillId ? 'smooth' : 'auto' });
    state.centeredSkillId = skillId;
  }

  function renderSkills(force) {
    syncSkillsWithSnapshot();
    const el = document.getElementById('tab-skills');
    const data = state.skills;
    if (!data) { patchHtml(el, `<div class="card muted">${T('載入中...', 'Loading...')}</div>`); return; }

    // Preserve horizontal scrollLeft on category tabs!
    const oldCatTabs = el.querySelector('.skill-cat-tabs');
    const savedCatScroll = oldCatTabs ? oldCatTabs.scrollLeft : 0;
    const oldSkillBar = el.querySelector('.skill-list-tabs');
    const savedSkillScroll = oldSkillBar ? oldSkillBar.scrollLeft : 0;

    if (!state.selectedSkillId) {
      const active = data.skills.find((s) => s.isActive);
      state.selectedSkillId = active?.id || data.skills[0]?.id || '';
    }
    const skill = data.skills.find((s) => s.id === state.selectedSkillId) || data.skills[0];
    if (!skill) { patchHtml(el, ''); return; }

    // Both rows of tabs share one floating bar, so what applies to the whole skill (food, gear, bait) comes below it.
    let catTabs = '';
    let html = '';

    if (skill.isLocked) {
      html += `<div class="card is-locked">
        <div class="row-between"><strong>${esc(skill.name)}</strong><span class="lock-badge">🔒 ${T('未解鎖', 'Locked')}</span></div>
        <div class="lock-conditions">${esc(skill.unlockConditions.join(' · '))}</div>
      </div>`;
    } else if (skill.isFarming) {
      if (skill.gear?.length) html += renderSkillGear(skill);
      catTabs = renderFarmingTabs(data.farming);
      html += renderFarmingContent(data.farming);
    } else if (skill.isRanching) {
      if (skill.gear?.length) html += renderSkillGear(skill);
      html += renderRanchingContent(data.ranching);
    } else {
      const cats = skill.categories || [];
      if (!state.selectedSkillCatId || !cats.some((c) => c.id === state.selectedSkillCatId)) {
        state.selectedSkillCatId = skill.activeCategoryId || cats[0]?.id || '';
      }
      const cat = cats.find((c) => c.id === state.selectedSkillCatId) || cats[0];
      if (skill.food) html += renderSkillFood(skill);
      if (skill.gear?.length) html += renderSkillGear(skill);
      if (skill.bait) html += renderBaitPicker(skill.bait);
      if (skill.astrologyBonus) html += renderAstrologyBonus(skill.astrologyBonus);
      if (cats.length > 1) {
        catTabs = `<div class="h-tabs skill-cat-tabs">${cats.map((c) => `
          <button type="button" class="h-tab ${c.id === cat?.id ? 'is-active' : ''} ${c.isLocked ? 'is-locked' : ''}" data-cat-id="${esc(c.id)}">
            ${esc(c.name)}${c.isLocked ? ' 🔒' : ''}${c.hasBestXp && showsExtra(EXTRA_INFO) ? `<span class="best-xp-tab" role="img" aria-label="${T('經驗最快', 'Fastest XP')}">${BEST_ICON}</span>` : ''}
          </button>`).join('')}</div>`;
      }
      if (cat) {
        if (cat.isLocked) {
          html += renderLockedCard(cat.name, cat.unlockConditions, renderEquipRequired(cat, true));
        }
        for (const sub of cat.subcategories || []) {
          if (sub.name) html += `<div class="section-label">${esc(sub.name)}</div>`;
          for (const rec of sub.recipes || []) {
            const locked = rec.isLocked;
            const cant = locked || !rec.canStart;
            const canOpen = hasDetails(rec);
            const open = canOpen && state.openDetails.has(rec.id);
            const equip = locked ? renderEquipRequired(rec) : '';
            const bestXp = rec.isBestXp && showsExtra(EXTRA_INFO) ? `<span class="best-xp" title="${T('目前能進行的項目中，平均每秒經驗最多', 'Most XP per second of what you can start now')}">${BEST_ICON}XP</span>` : '';
            html += `<div class="card skill-card ${locked ? 'is-locked' : ''} ${equip ? 'can-equip' : ''} ${open ? 'is-open' : ''}" data-key="rec:${esc(rec.id)}">
              <div class="recipe-row">
                <div class="row grow"><span class="icon-tile md">${renderEntryIcon(rec)}</span><div class="grow">
                  <div class="bold">${esc(rec.name)}${canOpen ? `<button type="button" class="card-toggle" data-open-rec="${esc(rec.id)}" aria-expanded="${open}" aria-label="${esc(rec.name)} ${T('詳細資訊', 'Details')}">${CARET_ICON}</button>` : ''}${bestXp}</div>
                  ${locked ? renderUnlockConditions(rec.unlockConditions) : rec.fishing ? renderFishingSpot(rec) : rec.constellation ? ''
                    : rec.agility ? (rec.itemInfo?.ingredients?.length ? renderRecipeCountLines({ ...rec.itemInfo, owned: null }, T('可跑', 'Runs')) : '')
                    : renderRecipeCountLines(rec.itemInfo)}
                </div></div>
                ${equip ? equip : locked ? (rec.isMasked ? '' : `<span class="lock-badge">🔒</span>`)
                  : state.pendingSkill?.recId === rec.id ? `<button type="button" class="pill-btn sm pending" disabled>${state.pendingSkill.stopping ? T('停止中…', 'Stopping…') : T('啟動中…', 'Starting…')}</button>`
                  : rec.isActive ? `<button type="button" class="pill-btn sm danger" data-stop-rec="${esc(rec.id)}">${T('停止', 'Stop')}</button>`
                  : cant && rec.itemInfo?.ingredients?.some((i) => i.insufficient) ? '<span class="action-space"></span>'
                  : cant ? `<span class="tiny red blocked-note">${esc(rec.blockedReason || T('材料不足', 'Short'))}</span>`
                  : `<button type="button" class="pill-btn sm go" data-start-skill="${esc(skill.id)}" data-start-cat="${esc(cat.id)}" data-start-rec="${esc(rec.id)}">${T('開始', 'Start')}</button>`}
              </div>
              ${rec.fishing ? renderPriorityPicker(rec) : ''}${rec.trap ? renderTrapPicker(rec, skill.traps || []) : ''}${rec.agility ? renderCourse(rec) : ''}${rec.constellation ? renderConstellation(rec) : ''}
            </div>${open ? renderDetails(rec) : ''}`;
          }
        }
      }
    }

    const skillTabs = data.skills.map((s) => renderSkillTab(s, s.id === skill.id)).join('');
    patchHtml(el, `<div class="skill-bar" data-key="skill-bar"><div class="h-tabs skill-list-tabs">${skillTabs}</div>${catTabs}</div>${html}`);
    const newSkillBar = el.querySelector('.skill-list-tabs');
    // Setting it again, even to the same value, would stop a smooth scroll halfway.
    if (newSkillBar && newSkillBar.scrollLeft !== savedSkillScroll) newSkillBar.scrollLeft = savedSkillScroll;
    centerSkillTab(newSkillBar, skill.id);
    const newCatTabs = el.querySelector('.skill-cat-tabs');
    if (newCatTabs) newCatTabs.scrollLeft = savedCatScroll;

    el.querySelectorAll('[data-skill-id]').forEach((b) => {
      on(b, 'click', () => {
        if (state.selectedSkillId !== b.dataset.skillId) state.openDetails.clear();
        state.selectedSkillId = b.dataset.skillId;
        state.selectedSkillCatId = '';
        renderSkills(true);
        scrollToListStart();
      });
    });
    el.querySelectorAll('[data-cat-id]').forEach((b) => {
      on(b, 'click', () => {
        state.selectedSkillCatId = b.dataset.catId;
        renderSkills(true);
        scrollToListStart();
      });
    });
    el.querySelectorAll('[data-start-rec]').forEach((b) => {
      on(b, 'click', () => sendSkillCommand(b.dataset.startRec, { action: 'start_skill', skillId: b.dataset.startSkill, categoryId: b.dataset.startCat, recipeId: b.dataset.startRec }));
    });
    el.querySelectorAll('[data-stop-rec]').forEach((b) => {
      on(b, 'click', () => sendSkillCommand(b.dataset.stopRec, { action: 'stop' }));
    });
    el.querySelectorAll('[data-equip-required]').forEach((b) => on(b, 'click', () => onEquipRequired(skill, b.dataset.equipRequired)));
    el.querySelectorAll('[data-open-rec]').forEach((b) => on(b, 'click', () => {
      const id = b.dataset.openRec;
      if (!state.openDetails.delete(id)) state.openDetails.add(id);
      renderSkills(true);
    }));
    el.querySelectorAll('[data-fish-priority]').forEach((b) => on(b, 'click', () => openPriorityMenu(b)));
    el.querySelectorAll('[data-hunt-trap]').forEach((b) => on(b, 'click', () => openTrapMenu(b)));
    el.querySelectorAll('[data-skill-gear]').forEach((b) => on(b, 'click', () => openSkillGear(b.dataset.skillGear)));
    el.querySelectorAll('[data-fish-bait]').forEach((b) => on(b, 'click', () => openBaitMenu(b)));
    el.querySelectorAll('[data-agility-path]').forEach((b) => on(b, 'click', () => openPathMenu(b)));
    el.querySelectorAll('[data-node-tab]').forEach((b) => on(b, 'click', () => toggleNodes(b)));
    el.querySelectorAll('[data-node-unlock]').forEach((b) => on(b, 'click', () => openNodeUnlock(b.dataset.nodeRec, b.dataset.nodeUnlock)));
    el.querySelectorAll('[data-astro-activate]').forEach((b) => {
      on(b, 'click', () => { b.disabled = true; sendCommand({ action: 'astrology_activate', itemId: b.dataset.astroActivate }).finally(() => { b.disabled = false; }); });
    });
    el.querySelectorAll('[data-farm-cat]').forEach((b) => {
      on(b, 'click', () => {
        state.selectedFarmCatId = b.dataset.farmCat;
        renderSkills(true);
        scrollToListStart();
      });
    });
    el.querySelectorAll('[data-farm-op]').forEach((b) => {
      on(b, 'click', () => {
        const op = b.dataset.farmOp;
        if (op === 'plant') openPlantModal(b.dataset.plotId, b.dataset.farmCatId);
        else if (op === 'compost') openCompostMenu(b);
        else if (op === 'water') sendPlotCommand({ action: 'farm_water', plotId: b.dataset.plotId });
        else sendCommand({ action: 'farm_' + op, plotId: b.dataset.plotId });
      });
    });
    wirePassiveButtons(el);
    wireCommonButtons(el);
  }

  function selectedFarmCategory(farm) {
    const cats = farm.categories || [];
    const cat = cats.find((c) => c.id === state.selectedFarmCatId) || cats[0];
    state.selectedFarmCatId = cat?.id || '';
    return cat;
  }

  function renderFarmingTabs(farm) {
    const cats = farm?.categories || [];
    if (cats.length < 2) return '';
    const cat = selectedFarmCategory(farm);
    return `<div class="h-tabs skill-cat-tabs">${cats.map((c) =>
      `<button type="button" class="h-tab ${c.id === cat.id ? 'is-active' : ''}" data-farm-cat="${esc(c.id)}">${esc(c.name)}${c.isLocked ? ' 🔒' : ''}</button>`
    ).join('')}</div>`;
  }

  function renderFarmingContent(farm) {
    if (!farm) return '';
    const cat = selectedFarmCategory(farm);
    // Both buttons cover every category, and only show while there is something to do.
    const sum = state.snapshot?.farmingSummary, all = showsExtra(EXTRA_FEATURES);
    let html = `<div class="row-between" style="margin-bottom:8px">
      <strong>${T('農耕', 'Farming')} Lv.${farm.level}</strong>
      <div class="row">
        ${all && sum?.waterableCount > 0 ? `<button type="button" class="pill-btn sm go" data-cmd="farm_water_all">${T('全部澆水', 'Water All')}</button>` : ''}
        ${all && sum?.readyCount > 0 ? `<button type="button" class="pill-btn sm go" data-cmd="farm_harvest_all">${T('全部收穫', 'Harvest All')}</button>` : ''}
      </div>
    </div>`;
    if (cat) {
      if (cat.isLocked) html += renderLockedCard(cat.name, cat.unlockConditions);
      for (const p of cat.plots || []) {
        html += `<div class="card ${p.isLocked ? 'is-locked' : ''}">
          <div class="row-between">
            <div class="row grow">${imgTag(p.recipeIconUrl)}<div class="grow">
              <div class="bold">${esc(p.name)}${p.recipeName ? ' · ' + esc(p.recipeName) : ''}</div>
              ${p.isLocked ? `<div class="lock-conditions">${esc(p.unlockConditions.join(' · '))}</div>`
                : p.state === 'growing' ? `<div class="small muted">${[fmtTime(p.remainingSeconds), esc(p.compostName || ''), p.isWatered ? T('已澆水', 'Watered') : ''].filter(Boolean).join(' · ')}</div>`
                : p.state === 'ready' ? `<div class="small green">${T('可收穫', 'Ready!')}</div>`
                : !p.isPurchased ? `<div class="small">${esc(p.purchaseCostText || '')}</div>`
                : `<div class="small muted">${T('空', 'Empty')}${p.compostName ? ' · ' + T(`已施肥：${esc(p.compostName)}`, `Compost: ${esc(p.compostName)}`) : ''}</div>`}
            </div></div>
            ${state.pendingSkill?.recId === 'plot:' + p.id ? `<button type="button" class="pill-btn sm pending" disabled>${T('處理中…', 'Working…')}</button>` : p.canHarvest ? `<button type="button" class="pill-btn sm go" data-farm-op="harvest" data-plot-id="${esc(p.id)}">${T('收穫', 'Harvest')}</button>`
              : p.canWater ? `<button type="button" class="pill-btn sm go" data-farm-op="water" data-plot-id="${esc(p.id)}">${T('澆水', 'Water')}</button>`
              : p.canPlant ? `${p.canCompost ? `<button type="button" class="pill-btn sm" data-farm-op="compost" data-plot-id="${esc(p.id)}" aria-haspopup="true">${T('施肥', 'Compost')}</button>` : ''}<button type="button" class="pill-btn sm go" data-farm-op="plant" data-plot-id="${esc(p.id)}" data-farm-cat-id="${esc(cat.id)}">${T('種植', 'Plant')}</button>`
              : p.canPurchase ? `<button type="button" class="pill-btn sm go" data-farm-op="buy" data-plot-id="${esc(p.id)}">${T('購買', 'Buy')}</button>`
              : p.isLocked ? `<span class="lock-badge">🔒</span>` : ''}
          </div>
          ${p.state === 'growing' ? `<div class="prog-track" style="margin-top:8px"><div class="prog-fill green" style="width:${Math.round(p.progress * 100)}%"></div></div>` : ''}
        </div>`;
      }
    }
    return html;
  }

  // Waits for the list, so the card never shows the old button again after the answer.
  async function sendPlotCommand(payload) {
    const pending = { recId: 'plot:' + payload.plotId };
    state.pendingSkill = pending;
    renderCurrentTab(true);
    try {
      await sendCommand(payload);
      await fetchTabData('skills');
    } finally {
      if (state.pendingSkill === pending) state.pendingSkill = null;
      renderCurrentTab(true);
    }
  }

  // Compost is used up at once, so the menu says how many it takes and the tap on a compost is the go-ahead.
  function openCompostMenu(anchor) {
    const plotId = anchor.dataset.plotId;
    const composts = state.skills?.farming?.composts || [];
    openDropdown(anchor, T('選擇堆肥（消耗 ×1）', 'Select Compost (uses 1)'),
      composts.map((c) => fishingOption(c, false, '', `×${fmt(c.quantity)}`)).join('')
      || `<div class="muted dropdown-empty">${T('倉庫沒有堆肥', 'No compost in the bank')}</div>`);
    wireFishingOptions((compostId) => {
      closeDropdown();
      sendPlotCommand({ action: 'farm_compost', plotId, compostId });
    });
  }

  // Building, buying animals and moving them stay in the game. The phone shows how every enclosure is doing.
  function renderRanchingContent(ranching) {
    const sum = state.snapshot?.ranchingSummary;
    const level = (v) => (v <= 0.5 ? 'red' : v <= 0.75 ? 'amber' : '');
    let html = '';
    if (sum?.isVisible) {
      const status = ranchingStatus(sum, true);
      html += `<div class="card passive-card" data-key="ranch-status">
        <div class="row-between"><strong>${T(`動物 ×${fmt(sum.animalCount)}`, `${fmt(sum.animalCount)} animals`)}</strong><span class="passive-chip ${status.chip[0]}">${status.chip[1]}</span></div>
        ${status.body}
      </div>`;
    }
    for (const l of ranching?.lands || []) {
      if (l.isLocked) { html += renderLockedCard(l.name, l.unlockConditions); continue; }
      html += `<div class="card" data-key="land:${esc(l.id)}">
        <div class="row">
          ${l.enclosureName ? `<span class="icon-tile md">${imgTag(l.enclosureIconUrl)}</span>` : ''}
          <div class="grow">
            <div class="bold">${esc(l.name)}</div>
            <div class="small muted">${l.enclosureName ? `${esc(l.enclosureName)} · ${T('動物', 'Animals')} ${fmt(l.animalCount)}/${fmt(l.animalLimit)}`
              : l.isPurchased ? T('尚無圍欄', 'No enclosure') : T(`未購買：${esc(l.purchaseCostText)}`, `Not bought: ${esc(l.purchaseCostText)}`)}</div>
          </div>
        </div>
        ${l.animals.length ? `<div class="animal-list small">${l.animals.map((a) => `<span class="animal-count">${imgTag(a.iconUrl, 'game-icon sm')}<span>${esc(a.name)} ×${fmt(a.count)}</span></span>`).join('')}</div>` : ''}
        ${l.animalCount > 0 ? passiveStats([
          [T('幸福度', 'Happiness'), pct(l.happiness), level(l.happiness)],
          [T('飽食度', 'Fed'), pct(l.hunger), level(l.hunger)],
          [T('完好度', 'Condition'), pct(l.maintenance), level(l.maintenance)],
          [T('滿意度', 'Satisfaction'), pct(l.satisfaction), level(l.satisfaction)],
        ]) : ''}
        ${l.animalsWantingPets > 0 ? passiveNotes([['amber', T(`想讓你摸摸的動物 ×${fmt(l.animalsWantingPets)}`, `${fmt(l.animalsWantingPets)} animals want to be petted`)]]) : ''}
      </div>`;
    }
    return html;
  }

  function openPlantModal(plotId, catId) {
    const farm = state.skills?.farming;
    const cat = farm?.categories?.find((c) => c.id === catId);
    if (!cat) return;
    let selectedCompost = '';
    const plot = cat.plots.find((p) => p.id === plotId);
    const compostHtml = !plot?.canCompost || (farm.composts || []).length === 0 ? '' : `
      <div class="section-label">${T('堆肥（選填）', 'Compost (optional)')}</div>
      <div class="h-tabs">${`<button type="button" class="h-tab is-active" data-compost="">${T('無', 'None')}</button>` +
        farm.composts.map((co) => `<button type="button" class="h-tab" data-compost="${esc(co.id)}">${esc(co.name)} ×${fmt(co.quantity)}</button>`).join('')}</div>`;
    const seedsHtml = (cat.seeds || []).map((sd) => `
      <div class="card ${sd.isLocked ? 'is-locked' : ''}">
        <div class="row-between">
          <div class="row grow">${imgTag(sd.iconUrl)}<div class="grow">
            <div class="bold">${esc(sd.name)}</div>
            ${sd.isLocked ? `<div class="lock-conditions">${esc(sd.unlockConditions.join(' · '))}</div>`
              : `<div class="small ${sd.owned < sd.seedCost ? 'red' : 'muted'}">${T('持有', 'Owned')} ${fmt(sd.owned)} / ${T('需要', 'Need')} ${fmt(sd.seedCost)}</div>`}
          </div></div>
          ${sd.isLocked ? `<span class="lock-badge">🔒</span>`
            : `<button type="button" class="pill-btn sm go" data-plant-seed="${esc(sd.id)}" ${sd.owned < sd.seedCost ? 'disabled' : ''}>${T('種植', 'Plant')}</button>`}
        </div>
      </div>`).join('');
    openModal(T('選擇產物', 'Select Product'), compostHtml + seedsHtml);
    document.querySelectorAll('[data-compost]').forEach((b) => {
      b.addEventListener('click', () => {
        selectedCompost = b.dataset.compost;
        document.querySelectorAll('[data-compost]').forEach((x) => x.classList.toggle('is-active', x === b));
      });
    });
    document.querySelectorAll('[data-plant-seed]').forEach((b) => {
      b.addEventListener('click', async () => {
        closeModal();
        await sendCommand({ action: 'farm_plant', plotId, recipeId: b.dataset.plantSeed, compostId: selectedCompost });
      });
    });
  }

  // ---- TAB 3: 戰鬥 (Combat) ----
  function foldHeader(id, title, canFold = true) {
    if (!canFold) return `<div class="section-label">${title}</div>`;
    const open = !state.folded.has(id);
    return `<div class="section-label fold-header">
      <button type="button" class="fold-title" data-fold="${id}" aria-expanded="${open}">${title}</button>
      <button type="button" class="fold-caret" data-fold="${id}" tabindex="-1" aria-hidden="true">${open ? '▲' : '▼'}</button>
    </div>`;
  }

  // This mod's own advice: for each combat skill, the monster and stance with the most XP per hour that cannot kill the player.
  const ADVICE_NOTES = () => ({
    searching: T('正在尋找推薦怪物……', 'Finding the best monsters...'),
    no_food: T('尚未選擇食物，選好後才會推薦怪物', 'Select food to see the best monsters'),
    food_empty: T('選擇的食物已用完，換成其他食物後才會推薦怪物', 'The selected food ran out. Select other food to see the best monsters'),
    cannot_attack: T('備妥彈藥或咒語後才會推薦怪物', 'Equip ammo or a spell to see the best monsters'),
    unsafe: T('沒有符合安全條件的怪物可推薦：傷害上限可能超過進食線', 'No monster is safe enough: the biggest hit can go over your eating line'),
    no_match: T('目前的武器沒有可推薦的怪物', 'No monster to recommend for this weapon'),
    failed: T('無法計算推薦怪物，原因已寫入模組記錄檔', 'Could not work out the best monsters. The reason is in the mod log')
  });
  const skillIcon = (b) => `<span role="img" title="${esc(b.skillName)}" aria-label="${esc(b.skillName)}">${imgTag(b.iconUrl, 'game-icon xs')}</span>`;

  function renderBestIcons(enemies) {
    if (!showsExtra(EXTRA_INFO)) return '';
    const skills = new Map(enemies.flatMap((en) => en.bestFor || []).map((b) => [b.skillId, b]));
    return skills.size ? `<span class="best-for">${[...skills.values()].map(skillIcon).join('')}</span>` : '';
  }

  function renderBestFor(en) {
    if (!showsExtra(EXTRA_INFO)) return '';
    const stances = new Map();
    for (const b of en.bestFor || []) stances.set(b.stanceName, [...(stances.get(b.stanceName) || []), b]);
    return [...stances].map(([name, skills]) => ` <span class="best-for">${skills.map(skillIcon).join('')}<span class="small">${esc(name)}</span></span>`).join('');
  }

  // Left: this mod's own comparison, as the game shows the chance to hit for the stance in use only. Right: the game's bonus.
  function renderStanceHit(st) {
    if (st.hitChance == null || !showsExtra(EXTRA_INFO)) return '';
    const arrow = st.matchup === 'best' ? '<span class="green">▲</span> ' : st.matchup === 'worst' ? '<span class="red">▼</span> ' : '';
    return `<span class="stance-note">${arrow}${T('命中機率', 'Chance to Hit')} ${st.hitChance}%</span>`;
  }

  function renderCombat(force) {
    const el = document.getElementById('tab-combat');
    const c = state.snapshot?.combat;
    if (!c) { patchHtml(el, `<div class="card muted">${T('載入中...', 'Loading...')}</div>`); return; }

    let html = `<div class="seg-bar">
      <button type="button" class="seg-btn ${state.combatSub === 'fight' ? 'is-active' : ''}" data-csub="fight">${T('戰鬥', 'Fight')}</button>
      <button type="button" class="seg-btn ${state.combatSub === 'gear' ? 'is-active' : ''}" data-csub="gear">${T('裝備', 'Gear')}</button>
      <button type="button" class="seg-btn ${state.combatSub === 'buffs' ? 'is-active' : ''}" data-csub="buffs">${T('增益', 'Buffs')}</button>
      <button type="button" class="seg-btn ${state.combatSub === 'slayer' ? 'is-active' : ''}" data-csub="slayer">${T('殺戮者', 'Slayer')}</button>
    </div>`;

    if (state.combatSub === 'fight') {
      const detailsOpen = !!c.details && state.openDetails.has(COMBAT_DRAWER);
      html += `<div class="card fight-card ${detailsOpen ? 'is-open' : ''}" data-key="fight-card">
        ${c.details ? `<div class="hp-toggle-area">${renderDualHpBars(c)}<button type="button" class="hp-toggle" data-combat-drawer aria-expanded="${detailsOpen}" aria-label="${T('詳細資訊', 'Details')}"></button></div>` : renderDualHpBars(c)}
        ${renderEatControls(c)}
      </div>${detailsOpen ? renderCombatDetails(c.details) : ''}`;

      // Full-width Stance rows (name and matchup left, skill icons + % and bonuses right; a side with one line is centred).
      // Folded, only the stance in use is left. Tapping it unfolds the list instead of choosing it again.
      const stances = c.stances || [];
      const stanceFolded = stances.length > 1 && state.folded.has('stance');
      const hasAutoStance = stances.length > 1 && showsExtra(EXTRA_FEATURES);
      const autoStance = hasAutoStance && c.isStanceAutomatic;
      const autoName = `${WARN_ICON}${T('最佳化', 'Optimal')}`;
      html += foldHeader('stance', T('攻擊姿態', 'Stance'), stances.length > 1) + '<div class="card stance-card">';
      for (const st of stanceFolded ? stances.filter((x) => x.isSelected) : stances) {
        html += `<button type="button" class="stance-row ${!st.isSelected ? '' : autoStance && !stanceFolded ? 'is-in-use' : 'is-selected'}" ${stanceFolded ? 'data-fold="stance" aria-expanded="false"' : `data-stance="${esc(st.id)}"`}>
          <div class="stance-side">
            <strong>${stanceFolded && autoStance ? `<span role="img" aria-label="${T('最佳化', 'Optimal')}">${WARN_ICON}</span>` : ''}${esc(st.name)}</strong>
            ${renderStanceHit(st)}
          </div>
          <div class="stance-side is-end">
            <div class="stance-shares">${st.xpShares.map((xs) => `<span class="stance-share-chip">${imgTag(xs.iconUrl, 'game-icon xs')}${xs.percent}%</span>`).join('')}</div>
            ${st.bonusEffects?.length ? `<span class="stance-note">${esc(st.bonusEffects.join(' · '))}</span>` : ''}
          </div>
        </button>`;
      }
      // One more choice in the list: the mod picks the stance, and the one it picked keeps a coloured name.
      if (hasAutoStance && !stanceFolded) html += `<button type="button" class="stance-row ${autoStance ? 'is-selected' : ''}" data-stance-auto><strong>${autoName}</strong></button>`;
      html += `</div>`;

      // Collapsible Combat Skill XP (trained by active stance first, with "再 OOO XP 升級")
      // Folded, only the skills that gain XP right now are left.
      const xpFolded = state.folded.has('xp');
      const xpSkills = (c.combatSkills || []).filter((sk) => !xpFolded || sk.isGaining);
      html += foldHeader('xp', T('戰鬥技能經驗', 'Combat XP'));
      if (xpSkills.length) {
        html += `<div class="card combat-xp-card">`;
        for (const sk of xpSkills) {
          html += `<div>
            <div class="row-between">
              <div class="row">${imgTag(sk.iconUrl, 'game-icon sm')}<span class="${sk.isGaining ? 'bold' : ''}">${esc(sk.name)} Lv.${sk.level}</span></div>
              ${sk.isGaining ? `<span class="small muted">${T('再', '')} ${fmt(sk.xpToNext)} XP ${T('升級', 'to next')}</span>` : ''}
            </div>
            <div class="prog-track" style="margin-top:4px"><div class="prog-fill ${sk.isGaining ? '' : 'green'}" style="width:${Math.round(sk.progress * 100)}%"></div></div>
          </div>`;
        }
        html += `</div>`;
      }

      // Native Area Categories (NO Can fight / All, NO Slayer tasks duplicate)
      const acats = c.areaCategories || [];
      if (!state.selectedAreaCatId || !acats.some((a) => a.id === state.selectedAreaCatId))
        state.selectedAreaCatId = acats[0]?.id || '';
      const acat = acats.find((a) => a.id === state.selectedAreaCatId) || acats[0];
      if (acats.length > 0) {
        const advice = showsExtra(EXTRA_INFO) && acat?.isAdvised ? ADVICE_NOTES()[c.monsterAdvice] || '' : '';
        html += `<div class="section-label"><span>${T('區域與怪物', 'Areas')}</span></div>`;
        html += `<div class="h-tabs">${acats.map((a) => `<button type="button" class="h-tab ${a.id === acat?.id ? 'is-active' : ''}" data-acat="${esc(a.id)}">${esc(a.name)}</button>`).join('')}</div>`;
        if (advice) html += `<div class="advice-note" role="status">${c.monsterAdvice === 'searching' ? '' : WARN_ICON}<span>${advice}</span></div>`;
        for (const area of acat?.areas || []) {
          const enemies = area.enemies || [];
          const canFold = enemies.length > 0;
          const open = !canFold || state.openAreas.has(area.id);
          html += `<div class="card area-card ${canFold ? 'can-fold' : ''} ${open && canFold ? 'is-unfolded' : ''} ${area.isLocked ? 'is-locked' : ''}">
            ${canFold ? `<button type="button" class="area-head" data-area="${esc(area.id)}" aria-expanded="${open}">
              <strong>${esc(area.name)}</strong>${renderBestIcons(enemies)}
              <span class="area-side">${!open && enemies.some((en) => en.isFighting) ? `<span class="green">${T('戰鬥中', 'Fighting')}</span>` : ''}<span class="area-caret" aria-hidden="true">${open ? '▲' : '▼'}</span></span>
            </button>` : `<div class="row-between" style="margin-bottom:6px">
              <strong>${esc(area.name)} ${area.isLocked ? '🔒' : ''}</strong>
              ${area.isDungeon && !area.isLocked ? `<button type="button" class="pill-btn sm go" data-dungeon="${esc(area.id)}">${T('開始挑戰地下城', 'Start Dungeon')}</button>` : ''}
            </div>`}
            ${area.isLocked ? renderUnlockConditions(area.unlockConditions) : ''}
            ${(open ? enemies : []).map((en) => `
              <div class="row-between" style="padding:6px 0;border-top:1px solid var(--border);opacity:${en.isLocked ? 0.6 : 1}">
                <div class="row grow">${renderEntryIcon(en, 'game-icon sm')}<div class="grow">
                  <div>${esc(en.name)}${en.isMasked ? '' : ` <span class="tiny muted">Lv.${en.combatLevel}${showsExtra(EXTRA_INFO) ? '' : ` · HP ${fmt(en.maxHp)}`}</span>${renderBestFor(en)}`}</div>
                  ${en.isLocked ? renderUnlockConditions(en.unlockConditions) : ''}
                </div></div>
                ${en.isLocked ? ''
                  : en.isFighting ? `<span class="green fight-cell">${T('戰鬥中', 'Fighting')}</span>`
                  : `<button type="button" class="pill-btn sm go fight-cell" data-fight-area="${esc(area.id)}" data-fight-enemy="${esc(en.id)}">${T('戰鬥', 'Fight')}</button>`}
              </div>`).join('')}
          </div>`;
        }
      }
    } else if (state.combatSub === 'gear') {
      html += `<div class="h-tabs">${(c.loadouts || []).map((lo) =>
        `<button type="button" class="h-tab ${lo.isSelected ? 'is-active' : ''} ${lo.isUnlocked ? '' : 'is-locked'}" data-loadout="${esc(lo.id)}">${esc(lo.name)}${lo.isUnlocked ? '' : ' 🔒'}</button>`
      ).join('')}</div>`;
      html += `<div class="gear-grid">${(c.equipmentSlots || []).map((sl) => `
        <button type="button" class="gear-slot-btn" data-gear-slot="${esc(sl.slotId)}">
          ${sl.iconUrl ? imgTag(sl.iconUrl) : `<span class="game-icon"></span>`}
          <span class="bold">${esc(sl.slotName)}</span>
          <span class="tiny muted">${esc(sl.equippedItemName || T('空', 'Empty'))}${sl.isStack ? ` <strong class="gear-count">×${fmt(sl.quantity)}</strong>` : ''}</span>
        </button>`).join('')}</div>`;
    } else if (state.combatSub === 'buffs') {
      for (const bg of c.BuffGroups || c.buffGroups || []) {
        html += `<div class="section-label">${esc(bg.title)}</div>`;
        for (const be of bg.entries || []) {
          html += `<div class="card ${be.isLocked ? 'is-locked' : ''}">
            <div class="row-between">
              <div class="row grow">${renderEntryIcon(be, 'game-icon sm')}<div class="grow">
                <div class="bold">${esc(be.name)}</div>
                ${be.isMasked ? renderUnlockConditions(be.unlockConditions)
                  : be.isLocked ? `<div class="lock-conditions">${esc(be.unlockConditions.join(' · '))}</div>`
                  : be.effects?.length ? `<div class="tiny muted">${esc(be.effects.join(' · '))}</div>` : ''}
              </div></div>
              ${be.isMasked ? '' : be.isLocked ? `<span class="lock-badge">🔒</span>`
                : `<button type="button" class="pill-btn sm ${be.isActive ? 'on' : ''}" data-buff-type="${esc(bg.type)}" data-buff-id="${esc(be.id)}">${be.isActive ? T('啟用中', 'ON') : T('啟用', 'Use')}</button>`}
            </div>
          </div>`;
        }
      }
    } else if (state.combatSub === 'slayer') {
      for (const sm of c.slayerMasters || []) {
        if (sm.isLocked) { html += renderLockedCard(sm.name, sm.unlockConditions); continue; }
        html += `<div class="card">
          <div class="row-between">
            <div class="row">${imgTag(sm.iconUrl, 'game-icon sm')}<strong>${esc(sm.name)}</strong></div>
            <button type="button" class="pill-btn sm slayer-side ${sm.autoSlayerEnabled ? 'on' : ''}" data-slayer-id="${esc(sm.id)}" data-slayer-op="toggle_auto">Auto ${sm.autoSlayerEnabled ? 'ON' : 'OFF'}</button>
          </div>
          ${sm.taskEnemyName ? `<div class="row-between" style="margin-top:14px">
                <div class="row">${imgTag(sm.taskEnemyIconUrl, 'game-icon sm')}<span>${esc(sm.taskEnemyName)} (${fmt(sm.taskProgress)}/${fmt(sm.taskLength)})</span></div>
                <button type="button" class="pill-btn sm slayer-side go" data-slayer-id="${esc(sm.id)}" data-slayer-op="fight">${T('立即戰鬥', 'Fight Now')}</button>
              </div>
              <div class="row" style="margin-top:14px;gap:6px">
                <button type="button" class="pill-btn sm" data-slayer-id="${esc(sm.id)}" data-slayer-op="reroll" ${sm.canAffordReroll ? '' : 'disabled'}>${T('重擲', 'Reroll')} (${sm.rerollCostText})</button>
                <button type="button" class="pill-btn sm" data-slayer-id="${esc(sm.id)}" data-slayer-op="extend" ${sm.canAffordExtend ? '' : 'disabled'}>${T('延長', 'Extend')} (${sm.extendCostText})</button>
              </div>`
            : `<div style="margin-top:8px"><button type="button" class="pill-btn sm go" data-slayer-id="${esc(sm.id)}" data-slayer-op="get">${T('領取任務', 'Get Task')}</button></div>`}
        </div>`;
      }
    }

    patchHtml(el, html);
    const showSub = (sub) => {
      state.combatSub = sub;
      localStorage.setItem(STORAGE_COMBAT_SUB, sub);
      renderCombat(true);
    };
    el.querySelectorAll('[data-csub]').forEach((b) => on(b, 'click', () => showSub(b.dataset.csub)));
    el.querySelectorAll('[data-combat-drawer]').forEach((b) => on(b, 'click', () => {
      if (!state.openDetails.delete(COMBAT_DRAWER)) state.openDetails.add(COMBAT_DRAWER);
      renderCombat(true);
    }));
    el.querySelectorAll('[data-stance]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'select_stance', stanceId: b.dataset.stance })));
    el.querySelectorAll('[data-stance-auto]').forEach((b) => on(b, 'click', async () => {
      if (state.snapshot?.combat?.isStanceAutomatic) return;
      if (await sendCommand({ action: 'stance_mode', stanceMode: 'optimal' }, true)) showToast(T('非遊戲原有功能，會自動換姿態，獲得經驗的技能也會改變', 'Not a game feature; it changes your stance, and with it which skills gain XP'), false, 5000);
    }));
    el.querySelectorAll('[data-fold]').forEach((b) => on(b, 'click', () => {
      const id = b.dataset.fold;
      if (!state.folded.delete(id)) state.folded.add(id);
      localStorage.setItem(STORAGE_FOLDED, [...state.folded].join(','));
      renderCombat(true);
    }));
    el.querySelectorAll('[data-area]').forEach((b) => on(b, 'click', () => {
      const id = b.dataset.area;
      if (!state.openAreas.delete(id)) state.openAreas.add(id);
      renderCombat(true);
    }));
    el.querySelectorAll('[data-acat]').forEach((b) => on(b, 'click', () => { state.selectedAreaCatId = b.dataset.acat; renderCombat(true); }));
    el.querySelectorAll('[data-fight-enemy]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'start_fight', areaId: b.dataset.fightArea, enemyId: b.dataset.fightEnemy })));
    el.querySelectorAll('[data-dungeon]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'start_fight', dungeonId: b.dataset.dungeon })));
    el.querySelectorAll('[data-loadout]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'swap_loadout', loadoutId: b.dataset.loadout })));
    el.querySelectorAll('[data-gear-slot]').forEach((b) => on(b, 'click', () => openGearSlotModal(b.dataset.gearSlot)));
    el.querySelectorAll('[data-buff-id]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'toggle_buff', buffType: b.dataset.buffType, buffId: b.dataset.buffId })));
    el.querySelectorAll('[data-slayer-op]').forEach((b) => on(b, 'click', async () => {
      const op = b.dataset.slayerOp;
      const ok = await sendCommand({ action: 'slayer_action', masterId: b.dataset.slayerId, buffType: op });
      // The player may have gone elsewhere while the game answered.
      if (!ok || op !== 'fight' || state.tab !== 'combat' || state.combatSub !== 'slayer') return;
      showSub('fight');
      document.getElementById('main-scroll').scrollTop = 0;
    }));
    wireCommonButtons(el);
  }

  function renderGearCandidate(cand, slotId, isTopUp = false) {
    return `
    <div class="card">
      <div class="row-between">
        <div class="row grow">${imgTag(cand.iconUrl)}<div class="grow">
          <div class="bold">${esc(cand.name)}</div>
          <div class="tiny ${cand.isEquipped ? 'on' : 'muted'} gear-count">${cand.isEquipped ? T('裝備中', 'Equipped') : T('倉庫', 'In bank')}${cand.isEquipped && !cand.isStack ? '' : ` <strong>×${fmt(cand.quantity)}</strong>`}</div>
          ${cand.requirements?.map((r) => `<div class="tiny ${r.isMet ? 'green' : 'red'}">${r.isMet ? '✓' : '✗'} ${esc(r.text)}</div>`).join('') || ''}
        </div></div>
        ${cand.isEquipped ? `<button type="button" class="pill-btn sm danger" data-unequip="${esc(cand.itemId)}" data-gear-slot-id="${esc(slotId)}">${T('卸下', 'Remove')}</button>`
          : `<button type="button" class="pill-btn sm go" data-equip="${esc(cand.itemId)}" data-gear-slot-id="${esc(slotId)}" ${cand.requirementsMet ? '' : 'disabled'}>${isTopUp ? T('補充', 'Add') : T('裝備', 'Equip')}</button>`}
      </div>
      ${cand.stats?.length ? `<div class="ing-line" style="margin-top:6px">${cand.stats.map((s) =>
        `<span>${esc(s.label)} ${esc(s.value)}${s.deltaText ? ` <span class="${s.delta > 0 ? 'green' : 'red'}">(${esc(s.deltaText)})</span>` : ''}</span>`
      ).join('')}</div>` : ''}
      ${cand.effects?.length ? `<div class="tiny muted" style="margin-top:4px">${esc(cand.effects.join(' · '))}</div>` : ''}
      ${cand.specialAttacks?.length ? `<div class="tiny" style="margin-top:4px">${esc(cand.specialAttacks.join(' · '))}</div>` : ''}
      ${cand.setBonuses?.length ? `<div class="tiny green" style="margin-top:4px">${T('套裝', 'Set')}: ${esc(cand.setBonuses.join(' · '))}</div>` : ''}
    </div>`;
  }

  async function openGearSlotModal(slotId) {
    openModal(T('載入裝備詳情...', 'Loading gear...'), `<div class="muted">${T('讀取中...', 'Loading...')}</div>`);
    try {
      const detail = await apiFetch(`/api/gear/slot?id=${encodeURIComponent(slotId)}`);
      const renderCand = (cand) => renderGearCandidate(cand, slotId);

      let html = '';
      if (detail.equipped) html += renderCand(detail.equipped);
      for (const cand of detail.candidates || []) html += renderCand(cand);
      if (!html) html = `<div class="muted">${T('倉庫中沒有可裝備的物品', 'No compatible gear in bank.')}</div>`;
      openModal(detail.slotName || slotId, html);
      document.querySelectorAll('[data-equip]').forEach((b) => b.addEventListener('click', async () => { closeModal(); await sendCommand({ action: 'equip_item', slotId, itemId: b.dataset.equip }); }));
      document.querySelectorAll('[data-unequip]').forEach((b) => b.addEventListener('click', async () => { closeModal(); await sendCommand({ action: 'unequip_item', itemId: b.dataset.unequip }); }));
    } catch { }
  }

  // Only choosing a food closes the menu. The switches stay in view and show their new state in place.
  function openFoodMenu(anchor, isOpen = false) {
    const c = state.snapshot?.combat;
    const skillId = anchor.dataset.foodSkill || null;
    const own = skillId && state.skills?.skills.find((s) => s.id === skillId)?.food;
    const foods = (own ? own.options.filter((f) => f.quantity > 0) : c?.availableFoods) || [];
    const chosen = own ? own.selected : c?.selectedFood;
    // Same choice as the mod makes: the topmost food that is left and not hidden in the game's list.
    const next = c?.isNextFoodAutomatic && chosen ? foods.find((f) => f.quantity > 0 && !f.isHidden && f.itemId !== chosen.itemId) : null;
    const toggle = (action, isOn, title, note) => `<button type="button" class="dropdown-item" role="switch" aria-checked="${!!isOn}" data-food-toggle="${action}">
          <span class="grow"><span class="bold">${WARN_ICON}${title}</span><span class="tiny muted dropdown-note">${note}</span></span>
          <span class="pill-btn sm ${isOn ? 'on' : ''}" aria-hidden="true">${isOn ? 'ON' : 'OFF'}</span>
        </button>`;
    const toggles = !c || !showsExtra(EXTRA_FEATURES) ? '' : `<div class="dropdown-toggles">
        ${toggle('food_auto_next', c.isNextFoodAutomatic, T('最佳化', 'Optimal'), T('目前的食物吃完後，自動換下一項', 'Takes the next food when this one runs out'))}
        ${toggle('food_auto_stop', c.stopsWithoutFood, T('食物耗盡時停止', 'Stop without food'), T('沒有食物且血量降到進食線時，停止目前的戰鬥、敏捷或偷竊', 'Stops combat, Agility or Thieving when no food is left and health is at the eating line'))}
      </div>`;
    const html = toggles + (foods.length === 0 ? `<div class="muted dropdown-empty">${T('倉庫沒有食物', 'No food in bank.')}</div>`
      : foods.map((f) => {
        const selected = f.itemId === chosen?.itemId;
        const auto = f.autoEatHealAmount !== f.healAmount ? `${T('自動', 'Auto')} +${fmt(f.autoEatHealAmount)} HP` : '';
        const notes = [auto, ...(f.effects || [])].filter(Boolean).join(' · ');
        return `<button type="button" class="dropdown-item ${selected ? 'is-selected' : ''}" data-pick-food="${esc(f.itemId)}">
          ${imgTag(f.iconUrl)}
          <span class="grow"><span class="bold">${esc(f.name)}</span>${f === next ? ` <span class="next-food">${T('下一項', 'Next')}</span>` : ''}${notes ? `<span class="tiny muted dropdown-note">${esc(notes)}</span>` : ''}</span>
          <span class="eat-stats green">×${fmt(f.quantity)} · +${fmt(f.healAmount)} HP</span>
        </button>`;
      }).join(''));
    const box = document.getElementById('dropdown');
    if (isOpen) box.querySelector('.food-menu').innerHTML = html;
    else openDropdown(anchor, T('選擇食物', 'Select Food'), `<div class="food-menu">${html}</div>`);
    document.querySelectorAll('[data-food-toggle]').forEach((b) => on(b, 'click', async () => {
      const flag = b.getAttribute('aria-checked') !== 'true';
      const isNext = b.dataset.foodToggle === 'food_auto_next';
      b.disabled = true;
      const ok = await sendCommand({ action: b.dataset.foodToggle, flag }, true);
      // The menu may have been closed, or another one opened, before the answer came.
      if (b.isConnected && !document.getElementById('dropdown-layer').classList.contains('hidden')) openFoodMenu(anchor, true);
      if (!ok) return;
      if (!flag) showToast(isNext ? T('已停用自動換下一項食物', 'Automatic next food is off') : T('已停用食物耗盡時停止', 'Stopping without food is off'));
      // Explained on switching it on, like the eating strategies.
      else showToast(isNext
        ? T('非遊戲原有功能，會依遊戲食物清單的順序換下一項', "Not a game feature; takes the next food in the order of the game's food list")
        : T('非遊戲原有功能，會停止目前的動作', 'Not a game feature; it stops what you are doing'), false, 5000);
    }));
    document.querySelectorAll('[data-pick-food]').forEach((b) => {
      b.addEventListener('click', async () => { closeDropdown(); await sendCommand({ action: 'select_food', skillId, itemId: b.dataset.pickFood }); });
    });
  }

  function openEatModeMenu(anchor) {
    const ae = state.snapshot?.combat?.autoEat || { mode: 'default', customPercent: 25 };
    let customPct = ae.customPercent || 25;
    let currentMode = ae.mode;
    const chooseMode = async (mode) => {
      const ok = await sendCommand({ action: 'eat_mode', eatMode: mode, customPercent: customPct }, true);
      if (!ok || mode === currentMode) return ok;
      currentMode = mode;
      // Explained once, on switching to it. Longer than other notices, so it can be read.
      if (mode === 'default') showToast(T('已切換為遊戲預設', 'Switched to Game Default'));
      else showToast(T('非遊戲原有功能，會改變進食方式', 'Not a game feature; changes how you eat'), false, 5000);
      return ok;
    };
    const option = (mode, title, note, extra = '') => `
      <div class="dropdown-item ${ae.mode === mode ? 'is-selected' : ''}" role="button" tabindex="0" data-emode="${mode}">
        <span class="grow"><span class="bold">${mode === 'default' ? '' : WARN_ICON}${title}</span><span class="tiny muted dropdown-note">${note}</span>${extra}</span>
      </div>`;
    const html =
      option('default', T('遊戲預設', 'Game Default'), T('依照遊戲原本的規則與門檻', 'Follow vanilla game auto-eat rules.')) +
      option('optimal', T('最佳化', 'Optimal'), T('進食線壓到敵人單次最大傷害（最低 5% 血量），只吃到剛好超過', 'Threshold at the enemy max hit (at least 5% HP); eats just enough to clear it.'),
        ae.mode === 'optimal' && ae.summary ? `<span class="tiny dropdown-note ${ae.oneShotWarning ? 'red' : 'green'}">${esc(ae.summary)}</span>` : '') +
      option('custom', `${T('自訂百分比', 'Custom %')}（<span id="custom-pct-label">${customPct}%</span>）`, T('最低 5%，補到不溢出為止', 'Minimum 5%, eats up to non-overflowing HP.'),
        `<input id="custom-pct-slider" type="range" min="5" max="95" value="${customPct}" class="range-slider" aria-label="${T('自訂百分比', 'Custom %')}" />`);
    openDropdown(anchor, T('進食策略', 'Eating Strategy'), html);
    const slider = document.getElementById('custom-pct-slider');
    slider.addEventListener('input', () => {
      customPct = Number(slider.value);
      document.getElementById('custom-pct-label').textContent = customPct + '%';
    });
    slider.addEventListener('change', async () => {
      const ok = await chooseMode('custom');
      if (ok) document.querySelectorAll('[data-emode]').forEach((o) => o.classList.toggle('is-selected', o.dataset.emode === 'custom'));
    });
    document.querySelectorAll('[data-emode]').forEach((o) => {
      o.addEventListener('click', async (e) => {
        if (e.target === slider) return;
        closeDropdown();
        await chooseMode(o.dataset.emode);
      });
    });
  }

  // ---- TAB 4: 總管 (Hub: 倉庫 / 商店 / 任務 / 完成度) ----
  function renderHub(force) {
    const el = document.getElementById('tab-hub');
    const oldSubTabs = el.querySelector('.hub-h-tabs');
    const savedScroll = oldSubTabs ? oldSubTabs.scrollLeft : 0;

    let html = `<div class="seg-bar">
      <button type="button" class="seg-btn ${state.hubSub === 'bank' ? 'is-active' : ''}" data-hsub="bank">${T('倉庫', 'Bank')}</button>
      <button type="button" class="seg-btn ${state.hubSub === 'shop' ? 'is-active' : ''}" data-hsub="shop">${T('商店', 'Shop')}</button>
      <button type="button" class="seg-btn ${state.hubSub === 'quests' ? 'is-active' : ''}" data-hsub="quests">${T('任務', 'Quests')}</button>
      <button type="button" class="seg-btn ${state.hubSub === 'completion' ? 'is-active' : ''}" data-hsub="completion">${T('完成度', 'Log')}</button>
    </div>`;

    if (state.hubSub === 'bank') html += renderBankBody();
    else if (state.hubSub === 'shop') html += renderShopBody();
    else if (state.hubSub === 'quests') html += renderQuestsBody();
    else html += renderCompletionBody();

    patchHtml(el, html);
    const newSubTabs = el.querySelector('.hub-h-tabs');
    if (newSubTabs) newSubTabs.scrollLeft = savedScroll;

    el.querySelectorAll('[data-hsub]').forEach((b) => on(b, 'click', () => {
      state.hubSub = b.dataset.hsub;
      localStorage.setItem(STORAGE_HUB_SUB, state.hubSub);
      updateHeader();
      renderHub(true);
      fetchTabData('hub');
    }));

    // Bank events
    const searchEl = document.getElementById('bank-search');
    if (searchEl) on(searchEl, 'input', () => { state.bankSearch = searchEl.value; renderHub(true); });
    el.querySelectorAll('[data-btab]').forEach((b) => on(b, 'click', () => {
      state.selectedBankTab = b.dataset.btab;
      localStorage.setItem(STORAGE_BANK_TAB, state.selectedBankTab);
      renderHub(true);
    }));
    el.querySelectorAll('[data-sell-id]').forEach((b) => on(b, 'click', () => {
      const it = state.bank?.allItems?.find((x) => x.itemId === b.dataset.sellId);
      if (it) openItemModal(it);
    }));

    // Shop events
    el.querySelectorAll('[data-scat]').forEach((b) => on(b, 'click', () => {
      state.selectedShopCatId = b.dataset.scat;
      renderHub(true);
    }));
    el.querySelectorAll('[data-sview]').forEach((b) => on(b, 'click', () => {
      state.shopView = b.dataset.sview;
      localStorage.setItem(STORAGE_SHOP_VIEW, state.shopView);
      renderHub(true);
    }));
    el.querySelectorAll('[data-buy-id]').forEach((b) => on(b, 'click', () => {
      for (const c of state.shop?.categories || []) {
        const p = c.purchases.find((x) => x.id === b.dataset.buyId);
        if (p) { openQuantityModal('buy', p); break; }
      }
    }));

    // Quest events
    el.querySelectorAll('[data-q-accept]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'quest_accept', questId: b.dataset.qAccept })));
    el.querySelectorAll('[data-q-claim]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'quest_claim', questId: b.dataset.qClaim })));
    el.querySelectorAll('[data-q-confirm]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'quest_confirm', questId: b.dataset.qId, taskId: b.dataset.qConfirm })));
    el.querySelectorAll('[data-q-deliver]').forEach((b) => on(b, 'click', () => {
      const task = state.quests?.inProgress.find((x) => x.id === b.dataset.qId)?.activeTasks.find((x) => x.id === b.dataset.qDeliver);
      openModal(T('確認交付物品', 'Confirm Delivery'), `${task ? renderQuestCosts(task.deliveryCosts) : ''}<p>${T('交付物品後無法復原，確定要交付嗎？', 'Handing in items consumes them. Continue?')}</p>`,
        `<button type="button" class="pill-btn grow" id="q-cancel">${T('取消', 'Cancel')}</button><button type="button" class="pill-btn go grow" id="q-ok">${T('確認交付', 'Deliver')}</button>`);
      on(document.getElementById('q-cancel'), 'click', closeModal);
      on(document.getElementById('q-ok'), 'click', async () => {
        closeModal();
        await sendCommand({ action: 'quest_deliver', questId: b.dataset.qId, taskId: b.dataset.qDeliver });
      });
    }));
    const lqTog = document.getElementById('lq-toggle');
    if (lqTog) on(lqTog, 'click', () => { state.lockedQuestsOpen = !state.lockedQuestsOpen; renderHub(true); });
    const cqTog = document.getElementById('cq-toggle');
    if (cqTog) on(cqTog, 'click', () => { state.completedQuestsOpen = !state.completedQuestsOpen; renderHub(true); });

    // Completion expand
    el.querySelectorAll('[data-comp-toggle]').forEach((b) => on(b, 'click', () => {
      const id = b.dataset.compToggle;
      state.expandedCompCats[id] = !state.expandedCompCats[id];
      renderHub(true);
    }));
  }

  // "Other" is this mod's own group, so the game has no icon for it. Drawn in the flat style of the game's skill icons.
  const POUCH_ICON = `<svg class="game-icon xs" viewBox="0 0 32 32" aria-hidden="true">
    <path fill="#a8703a" d="M11 11h10c5 4 8 9 8 13 0 4-4 6-13 6S3 28 3 24c0-4 3-9 8-13z"/>
    <path fill="#c98d4e" d="M11 11h5c-5 4-8 9-8 14 0 2 1 4 2 5-5-1-7-3-7-6 0-4 3-9 8-13z"/>
    <path fill="#c98d4e" d="M9 3c2 1 3 1 4 0 2 1 4 1 6 0 1 1 2 1 4 0l-3 6h-8z"/>
    <rect fill="#f2c14e" x="9" y="8" width="14" height="4" rx="2"/></svg>`;

  function renderBankBody() {
    const b = state.bank;
    if (!b) return `<div class="card muted">${T('載入倉庫中...', 'Loading bank...')}</div>`;

    let html = `<div class="card row-between" style="padding:10px 14px">
      <span>${T(`倉庫空間 ${b.summary.usedSlots}/${b.summary.maxSlots}`, `${b.summary.usedSlots}/${b.summary.maxSlots} slots`)}</span>
      <span class="bold">${fmt(b.summary.gold)} GP</span>
    </div>
    <input id="bank-search" class="search-input" type="search" value="${esc(state.bankSearch)}" placeholder="${T('搜尋整個倉庫...', 'Search entire bank...')}" />`;

    const query = state.bankSearch.trim().toLowerCase();
    if (query) {
      const hits = (b.allItems || []).filter((i) => i.name.toLowerCase().includes(query));
      html += `<div class="item-grid">${hits.map(renderBankTile).join('') || `<div class="muted">${T('找不到符合的物品', 'No matching items.')}</div>`}</div>`;
      return html;
    }

    const tabs = b.tabs || [];
    // The choice is kept while its tab is away: sold empty, or another level of extra content with other tabs.
    const selected = tabs.some((t) => t.id === state.selectedBankTab) ? state.selectedBankTab : 'all';

    html += `<div class="h-tabs hub-h-tabs">
      <button type="button" class="h-tab ${selected === 'all' ? 'is-active' : ''}" data-btab="all">${T('全部', 'All')}</button>
      ${tabs.map((t) => `<button type="button" class="h-tab ${t.id === selected ? 'is-active' : ''}" data-btab="${esc(t.id)}">${t.id === 'other' ? POUCH_ICON : imgTag(t.iconUrl, `game-icon ${t.name ? 'xs' : 'sm'}`)}${esc(t.name)}</button>`).join('')}
    </div>`;

    if (selected === 'all') {
      html += `<div class="item-grid">${(b.allItems || []).map(renderBankTile).join('')}</div>`;
    } else {
      const tab = tabs.find((t) => t.id === selected);
      for (const sg of tab?.subgroups || []) {
        html += `${sg.name ? `<div class="section-label">${esc(sg.name)}</div>` : ''}<div class="item-grid">${sg.items.map(renderBankTile).join('')}</div>`;
      }
    }
    return html;
  }

  function renderBankTile(it) {
    return `<button type="button" class="item-tile ${it.isLocked ? 'locked' : ''}" data-key="item:${esc(it.itemId)}" data-sell-id="${esc(it.itemId)}">
      <span class="icon-tile md">${imgTag(it.iconUrl)}</span>
      <div class="grow" style="min-width:0">
        <div class="bold" style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap">${esc(it.name)} ${it.isLocked ? '🔒' : ''}</div>
        <div class="tiny muted">×${fmt(it.quantity)} · ${fmt(it.unitSellPrice)} GP</div>
      </div>
    </button>`;
  }

  function renderShopBody() {
    const s = state.shop;
    if (!s) return `<div class="card muted">${T('載入商店中...', 'Loading shop...')}</div>`;
    const cats = s.categories || [];
    if (!state.selectedShopCatId || !cats.some((c) => c.id === state.selectedShopCatId))
      state.selectedShopCatId = cats[0]?.id || '';
    const cat = cats.find((c) => c.id === state.selectedShopCatId) || cats[0];

    let html = `<div class="card row-between" style="padding:10px 14px">
      <span class="bold">${fmt(s.gold)} GP</span>
      <span class="muted small">${T('殺戮者硬幣', 'SC')}: ${fmt(s.slayerCoins)}</span>
    </div>
    <div class="h-tabs hub-h-tabs">${cats.map((c) =>
      `<button type="button" class="h-tab ${c.id === cat?.id ? 'is-active' : ''} ${c.isLocked ? 'is-locked' : ''}" data-scat="${esc(c.id)}">${esc(c.name)}${c.isLocked ? ' 🔒' : ''}</button>`
    ).join('')}</div>`;

    if (cat?.isLocked) {
      html += renderLockedCard(cat.name, cat.unlockConditions);
    } else if (cat) {
      html += `<div class="seg-bar">
        <button type="button" class="seg-btn ${state.shopView === 'open' ? 'is-active' : ''}" data-sview="open">${T('未購買', 'Not purchased')}</button>
        <button type="button" class="seg-btn ${state.shopView === 'owned' ? 'is-active' : ''}" data-sview="owned">${T('已購買', 'Purchased')}</button>
      </div>`;
    }
    const shown = (cat?.purchases || []).filter((p) => !!p.isPurchased === (state.shopView === 'owned'));
    if (cat && !cat.isLocked && !shown.length)
      html += `<div class="card muted">${state.shopView === 'owned' ? T('這個分類沒有已購買的商品', 'Nothing purchased in this category.')
        : T('這個分類沒有未購買的商品', 'Everything in this category is purchased.')}</div>`;
    for (const p of shown) {
      const locked = p.isLocked && !p.isPurchased;
      html += `<div class="card ${locked ? 'is-locked' : ''}" data-key="shop:${esc(p.id)}">
        <div class="row-between">
          <div class="row grow">${imgTag(p.iconUrl)}<div class="grow">
            <div class="bold">${esc(p.name)} ${locked ? '🔒' : ''}</div>
            ${p.description ? `<div class="tiny muted">${esc(p.description)}</div>` : ''}
            ${renderShopEffects(p)}
            ${locked ? `<div class="lock-conditions">${esc(p.unlockConditions.join(' · '))}</div>`
              : p.isPurchased ? '' : `<div class="ing-line">${(p.unitCosts || []).map((c) => `<span class="ing-chip ${c.insufficient ? 'short' : ''}">${imgTag(c.iconUrl, 'game-icon xs')}${fmt(c.required)}</span>`).join('')}</div>`}
          </div></div>
          ${locked ? `<span class="lock-badge">🔒</span>`
            : p.isPurchased ? ''
            : `<button type="button" class="pill-btn sm go" data-buy-id="${esc(p.id)}" ${p.maxAffordable <= 0 ? 'disabled' : ''}>${T('購買', 'Buy')}</button>`}
        </div>
      </div>`;
    }
    return html;
  }

  // Like the game: the bonuses of the purchase, then what it gives with the effects from the item's own tooltip.
  function renderShopEffects(p) {
    const line = (e) => `<div>${esc(e)}</div>`;
    const given = (p.provides || []).map((g) => {
      // The card already shows this name and picture.
      const same = g.quantity === 1 && g.name === p.name;
      return (same ? '' : `<div class="shop-given">${imgTag(g.iconUrl, 'game-icon xs')}<span>${esc(g.name)} <strong>×${fmt(g.quantity)}</strong></span></div>`)
        + `<div class="${same ? '' : 'shop-given-effects'}">${g.healAmount > 0 ? line(`+${fmt(g.healAmount)} HP`) : ''}${g.effects.map(line).join('')}</div>`;
    }).join('');
    const own = (p.effects || []).map(line).join('');
    return own || given ? `<div class="shop-effects">${own}${given}</div>` : '';
  }

  // What a quest step asks to hand in. Like the game, always with how many are owned, in green or red.
  function renderQuestCosts(costs, delivered) {
    const rows = costs.map((c, n) => `<span class="need-label">${n === 0 ? T('需要', 'Needs') : ''}</span>${imgTag(c.iconUrl, 'game-icon xs')}
      <span class="need-body"><span>${esc(c.name)} <strong>×${fmt(c.required)}</strong></span>${delivered ? '<span class="need-right enough">✓</span>'
        : `<span class="need-right ${c.insufficient ? 'short' : 'enough'}">${T('持有', 'Owned')} ${fmt(c.available)}</span>`}</span>`).join('');
    return `<div class="recipe-info ${delivered ? 'is-done' : ''}"><div class="need-grid">${rows}</div></div>`;
  }

  function renderQuestGoals(goals) {
    return goals.map((g) => `<div class="quest-goal ${g.isComplete ? 'is-done' : ''}"><span class="quest-check">${g.isComplete ? '✓' : ''}</span><span>${g.isOr ? `${T('或', 'or')} ` : ''}${esc(g.text)}</span></div>`).join('');
  }

  // Same order as the game: goals with their progress, goals to confirm, then items to hand in.
  function renderQuestTask(entry, tk) {
    const ids = `data-q-id="${esc(entry.id)}"`;
    const conditions = tk.conditionGoals || [], costs = tk.deliveryCosts || [];
    return `
          ${tk.description ? `<div class="small quest-step">${esc(tk.description)}</div>` : ''}
          ${renderQuestGoals(tk.goals || [])}
          ${conditions.length ? `<div class="quest-row"><div>${renderQuestGoals(conditions)}</div>
            ${tk.conditionGoalsConfirmed ? '<span class="tiny green">✓</span>'
              : `<button type="button" class="pill-btn sm go" ${ids} data-q-confirm="${esc(tk.id)}" ${tk.needsConfirmation ? '' : 'disabled'}>${T('確認', 'Confirm')}</button>`}</div>` : ''}
          ${costs.length ? `<div class="quest-row">${renderQuestCosts(costs, !tk.hasDeliveryCosts)}
            ${tk.hasDeliveryCosts ? `<button type="button" class="pill-btn sm go" ${ids} data-q-deliver="${esc(tk.id)}" ${tk.costsMet ? '' : 'disabled'}>${T('交付', 'Deliver')}</button>` : ''}</div>` : ''}`;
  }

  function renderQuestsBody() {
    const q = state.quests;
    if (!q) return `<div class="card muted">${T('載入任務中...', 'Loading quests...')}</div>`;
    const renderQuest = (entry) => entry.state === 'locked' ? renderLockedCard(entry.name, entry.unlockConditions) : `
      <div class="card">
        <div class="row-between">
          <strong>${esc(entry.name)}</strong>
          ${entry.state === 'claimable' ? `<button type="button" class="pill-btn sm go" data-q-claim="${esc(entry.id)}">${T('領取獎勵', 'Claim')}</button>`
            : entry.state === 'available' ? `<button type="button" class="pill-btn sm go" data-q-accept="${esc(entry.id)}">${T('開始任務', 'Start Quest')}</button>`
            : `<span class="tiny muted">${entry.stepCount ? T(`任務步驟：${entry.stepsDone} / ${entry.stepCount}`, `Quest step: ${entry.stepsDone} / ${entry.stepCount}`) : ''}</span>`}
        </div>
        <div class="small muted">${esc(entry.description)}</div>
        ${entry.rewardTexts?.length ? `<div class="tiny muted" style="margin-top:4px">${T('獎勵', 'Rewards')}: ${esc(entry.rewardTexts.join(' · '))}</div>` : ''}
        ${(entry.activeTasks || []).map((tk) => renderQuestTask(entry, tk)).join('')}
      </div>`;

    let html = '';
    if (q.claimable.length) html += `<div class="section-label">${T('獎勵待領取', 'Claimable')}</div>` + q.claimable.map(renderQuest).join('');
    if (q.inProgress.length) html += `<div class="section-label">${T('進行中', 'In Progress')}</div>` + q.inProgress.map(renderQuest).join('');
    if (q.available.length) html += `<div class="section-label">${T('可開始', 'Available')}</div>` + q.available.map(renderQuest).join('');
    if (q.locked.length) {
      html += `<div class="section-label" style="cursor:pointer" id="lq-toggle"><span>${T('未解鎖', 'Locked')} (${q.locked.length})</span><span>${state.lockedQuestsOpen ? '▲' : '▼'}</span></div>`;
      if (state.lockedQuestsOpen) html += q.locked.map(renderQuest).join('');
    }
    if (q.completed.length) {
      html += `<div class="section-label" style="cursor:pointer" id="cq-toggle"><span>${T('已完成', 'Completed')} (${q.completed.length})</span><span>${state.completedQuestsOpen ? '▲' : '▼'}</span></div>`;
      if (state.completedQuestsOpen) html += q.completed.map(renderQuest).join('');
    }
    return html || `<div class="card muted">${T('尚無任務資料', 'No quests found.')}</div>`;
  }

  function renderCompletionBody() {
    const c = state.completion;
    if (!c) return `<div class="card muted">${T('載入完成度中...', 'Loading completion...')}</div>`;
    let html = `<div class="card">
      <div class="row-between"><strong>${T('總完成度', 'Total Completion')}</strong><span class="bold">${c.totalPercent}%</span></div>
      <div class="prog-track" style="margin-top:8px"><div class="prog-fill" style="width:${c.totalPercent}%"></div></div>
    </div>`;
    for (const cat of c.categories || []) {
      const open = !!state.expandedCompCats[cat.id];
      html += `<div class="card">
        <div class="row-between" ${cat.hasDetails ? `style="cursor:pointer" data-comp-toggle="${esc(cat.id)}"` : ''}>
          <strong>${esc(cat.name)}</strong>
          <span>${fmt(cat.current)}/${fmt(cat.maximum)} · <span>${cat.percent}%</span>${cat.hasDetails ? (open ? ' ▲' : ' ▼') : ''}</span>
        </div>
        <div class="prog-track" style="margin-top:6px"><div class="prog-fill green" style="width:${cat.percent}%"></div></div>
        ${cat.hasDetails && open ? `<div style="margin-top:8px">${(cat.entries || []).map((e) => `
          <div class="row-between" style="padding:4px 0;border-top:1px solid var(--border)">
            <div class="row">${!e.isUnknown ? imgTag(e.iconUrl, 'game-icon sm') : e.iconUrl ? `<span class="silhouette">${imgTag(e.iconUrl, 'game-icon sm')}</span>` : `<span class="game-icon sm" style="text-align:center">?</span>`}<span class="${e.isComplete ? 'green' : ''}">${esc(e.name)}</span></div>
            <span class="tiny muted">${esc(e.valueText)}</span>
          </div>`).join('')}</div>` : ''}
      </div>`;
    }
    return html;
  }

  // ---- Bank item: the actions the game's own bank offers for it, then selling ----
  function openItemModal(item) {
    const use = state.bank?.uses?.[item.itemId];
    const actions = [];
    if (use?.open) actions.push(['open', T('開啟', 'Open')]);
    if (use?.bury) actions.push(['bury', T('埋葬', 'Bury')]);
    if (use?.upgrades?.length) actions.push(['upgrade', T('升級', 'Upgrade')]);
    // The game's lock only prevents selling.
    if (!item.isLocked) actions.push(['sell', T('出售', 'Sell')]);
    if (!actions.length) {
      showToast(T('此物品已在倉庫鎖定', 'Item is locked in bank'), true);
      return;
    }
    // Upgrading uses up other materials too, so it is never the first choice.
    const first = actions.find(([id]) => id !== 'upgrade') || actions[0];
    let upgradeId = use?.upgrades?.length === 1 ? use.upgrades[0].id : null;

    const show = (action) => {
      if (action === 'upgrade') openQuantityModal('upgrade', item, { use, upgrade: use.upgrades.find((u) => u.id === upgradeId), actions });
      else openQuantityModal(action, item, { use, actions });
      document.querySelectorAll('[data-item-action]').forEach((b) => on(b, 'click', () => show(b.dataset.itemAction)));
      document.querySelectorAll('[data-upgrade-id]').forEach((b) => on(b, 'click', () => { upgradeId = b.dataset.upgradeId; show('upgrade'); }));
    };
    show(first[0]);
  }

  const renderRequirementLines = (list) => (list || []).map((r) =>
    `<div class="small ${r.isMet ? 'green' : 'red'}">${r.isMet ? '✓' : '✗'} ${esc(r.text)}</div>`).join('');

  const dropQuantity = (d) => (d.minQuantity === d.maxQuantity ? fmt(d.minQuantity) : `${fmt(d.minQuantity)}–${fmt(d.maxQuantity)}`);

  function renderUseDetails(mode, { use, upgrade }) {
    if (mode === 'open') {
      const rows = (label, drops, chance) => drops.map((d, n) => `<span class="need-label">${n === 0 ? label : ''}</span>${imgTag(d.iconUrl, 'game-icon xs')}
        <span class="need-body"><span>${esc(d.name)} <strong>×${dropQuantity(d)}</strong></span>${chance ? `<strong class="need-right">${fmtChance(d.chance)}</strong>` : ''}</span>`).join('');
      const always = use.open.drops.filter((d) => d.chance >= 1);
      return `${use.open.requirementsMet ? '' : renderRequirementLines(use.open.requirements)}
        <div class="recipe-info item-use"><div class="need-grid">${rows(T('必定獲得', 'Always'), always, false)}${rows(T('可能獲得', 'Possible'), use.open.drops.filter((d) => d.chance < 1), true)}</div></div>`;
    }
    if (mode !== 'upgrade') return '';
    const choices = use.upgrades.length === 1 ? '' : use.upgrades.map((u) =>
      `<button type="button" class="pill-btn upgrade-choice ${u === upgrade ? 'on' : ''}" data-upgrade-id="${esc(u.id)}">${imgTag(u.iconUrl, 'game-icon sm')}<span>${esc(u.name)}</span></button>`).join('');
    if (!upgrade) return `<div class="section-label">${T('選擇升級', 'Select upgrade')}</div>${choices}`;
    const costs = upgrade.costs.map((c, n) => `<span class="need-label">${n === 0 ? T('材料', 'Needs') : ''}</span>${imgTag(c.iconUrl, 'game-icon xs')}
      <span class="need-body"><span>${esc(c.name)} <strong>×${fmt(c.required)}</strong></span><span class="need-right ${c.insufficient ? 'short' : 'enough'}">${T('持有', 'Owned')} ${fmt(c.available)}</span></span>`).join('');
    return `${choices}${upgrade.requirementsMet ? '' : renderRequirementLines(upgrade.requirements)}
      <div class="recipe-info item-use"><div class="need-grid"><span class="need-label">${T('升級為', 'Into')}</span>${imgTag(upgrade.iconUrl, 'game-icon xs')}
        <span class="need-body"><span>${esc(upgrade.name)} <strong>×${fmt(upgrade.quantityPerUpgrade)}</strong></span></span>${costs}</div></div>`;
  }

  function showOpenResult(result) {
    const left = result.requested - result.opened;
    const note = result.isBankFull ? T(`倉庫空間不足，未開啟 ×${fmtFull(left)}`, `Not enough bank space. ${fmtFull(left)} left unopened.`)
      : left > 0 ? T(`尚未開啟 ×${fmtFull(left)}`, `${fmtFull(left)} left unopened.`) : '';
    openModal(T(`已開啟 ×${fmtFull(result.opened)}`, `Opened ${fmtFull(result.opened)}`), `
      <div class="small muted" style="margin-bottom:10px">${esc(result.name)}</div>
      ${note ? `<div class="small amber" style="margin-bottom:10px">${note}</div>` : ''}
      <div class="item-grid">${result.found.map((f) => `<div class="item-tile found-item ${f.isNew ? 'is-new' : ''}">
        <span class="icon-tile md">${imgTag(f.iconUrl)}</span>
        <div class="grow" style="min-width:0"><div class="bold">${esc(f.name)}</div>
          <div class="tiny muted">×${fmtFull(f.quantity)}${f.isNew ? ` <span class="on">${T('新物品', 'New')}</span>` : ''}</div></div></div>`).join('')}</div>`,
      `<button type="button" class="pill-btn full" id="open-done">${T('關閉', 'Close')}</button>`);
    on(document.getElementById('open-done'), 'click', closeModal);
  }

  // ---- Choosing a quantity: use or sell a bank item, or buy from the shop ----
  function openQuantityModal(mode, target, { use, upgrade, actions = [] } = {}) {
    const isSell = mode === 'sell';
    const isBuy = mode === 'buy';
    const requirementsMet = mode === 'open' ? use.open.requirementsMet : mode === 'upgrade' ? !!upgrade?.requirementsMet : true;
    const maxQty = !requirementsMet ? 0 : isBuy ? target.maxAffordable : mode === 'upgrade' ? upgrade.maxTimes : target.quantity;
    let qty = maxQty > 0 ? 1 : 0;
    // A purchase can cost several things at once (e.g. bars and GP), so list every one of them.
    const prices = isSell ? [{ required: target.unitSellPrice, name: target.sellCurrencyName || 'GP' }]
      : mode === 'bury' ? [{ required: use.bury.perItem, name: use.bury.currencyName }]
      : isBuy ? (target.unitCosts || []) : [];
    const priceText = (n) => prices.map((c) => `${mode === 'bury' ? '+' : ''}${fmtFull(n * c.required)} ${c.name}`).join(' + ');
    const verb = { open: T('開啟', 'Open'), bury: T('埋葬', 'Bury'), upgrade: T('升級', 'Upgrade'), sell: T('出售', 'Sell'), buy: T('購買', 'Buy') }[mode];
    const confirmLabel = (n) => [`${verb}${single ? '' : ' ' + fmtFull(n)}`, priceText(n)].filter(Boolean).join(' · ');
    // Nothing to choose: upgrades (or anything only one more of can be bought), or a use that is not possible yet.
    const single = (isBuy && maxQty <= 1) || (!isBuy && !isSell && maxQty <= 0);

    const increments = [10, 100, 1000, 10000].filter((n) => n <= maxQty);

    const renderBody = () => `${actions.length < 2 ? '' : `<div class="seg-bar">${actions.map(([id, name]) =>
        `<button type="button" class="seg-btn ${id === mode ? 'is-active' : ''}" data-item-action="${id}">${name}</button>`).join('')}</div>`}
      <div class="row" style="margin-bottom:12px">
        ${imgTag(target.iconUrl, 'game-icon lg')}
        <div>
          <div class="bold">${esc(target.name)}</div>
          <div class="small muted">${esc([
            !isBuy ? `${T('持有', 'Owned')}: ${fmtFull(target.quantity)}` : single ? '' : `${T('最多可買', 'Max affordable')}: ${fmtFull(maxQty)}`,
            priceText(1),
          ].filter(Boolean).join(' · '))}</div>
        </div>
      </div>${renderUseDetails(mode, { use, upgrade })}` + (single ? '' : `
      <div class="qty-row">
        <button type="button" class="qty-step-btn" id="q-minus">−</button>
        <input type="number" class="qty-input" id="q-val" min="0" max="${maxQty}" value="${qty}" />
        <button type="button" class="qty-step-btn" id="q-plus">+</button>
      </div>
      <div class="qty-quick-grid">
        ${increments.map((n) => `<button type="button" class="pill-btn sm" data-q-add="${n}">+${fmtFull(n)}</button>`).join('')}
        <button type="button" class="pill-btn sm" id="q-zero">${T('歸零', 'Clear')}</button>
        ${!isBuy && mode !== 'upgrade' && maxQty > 1 ? `<button type="button" class="pill-btn sm" id="q-keep1">${T('全部（保留 1）', 'All but 1')}</button>` : ''}
        <button type="button" class="pill-btn sm" id="q-all">${!isBuy && mode !== 'upgrade' ? T('全部', 'All') : T('最大', 'Max')}</button>
      </div>`);

    const renderFooter = () =>
      `<button type="button" class="pill-btn go full" id="q-confirm" ${qty <= 0 ? 'disabled' : ''}>${esc(confirmLabel(qty))}</button>`;

    const syncUi = () => {
      qty = Math.max(0, Math.min(maxQty, Math.floor(qty)));
      const input = document.getElementById('q-val');
      if (input) input.value = String(qty);
      const btn = document.getElementById('q-confirm');
      if (btn) {
        btn.disabled = qty <= 0;
        btn.textContent = confirmLabel(qty);
      }
    };

    openModal(actions.length > 1 ? T('物品', 'Item') : isBuy ? T('購買物品', 'Buy Item') : `${verb}${T('物品', ' Item')}`, renderBody(), renderFooter());

    document.getElementById('q-confirm').addEventListener('click', async () => {
      const typed = single ? qty : parseInt(document.getElementById('q-val').value, 10) || qty;
      const clamped = Math.max(0, Math.min(maxQty, typed));
      if (clamped <= 0) return;
      closeModal();
      if (isSell) await sendCommand({ action: 'sell_item', itemId: target.itemId, quantity: clamped });
      else if (mode === 'open') {
        const result = await sendCommand({ action: 'open_item', itemId: target.itemId, quantity: clamped }, true);
        if (result) showOpenResult(result);
      } else if (mode === 'bury') await sendCommand({ action: 'bury_item', itemId: target.itemId, quantity: clamped });
      else if (mode === 'upgrade') await sendCommand({ action: 'upgrade_item', itemId: target.itemId, recipeId: upgrade.id, quantity: clamped });
      else await sendCommand({ action: 'buy_shop', purchaseId: target.id, quantity: clamped });
    });
    if (single) return;

    const bindHold = (el, delta) => {
      let timer = 0;
      const step = () => { qty += delta; syncUi(); };
      const start = (e) => { e.preventDefault(); step(); timer = setInterval(step, 110); };
      const stop = () => { clearInterval(timer); };
      el.addEventListener('pointerdown', start);
      ['pointerup', 'pointerleave', 'pointercancel'].forEach((ev) => el.addEventListener(ev, stop));
    };
    bindHold(document.getElementById('q-minus'), -1);
    bindHold(document.getElementById('q-plus'), 1);

    document.getElementById('q-val').addEventListener('input', (e) => {
      qty = parseInt(e.target.value, 10) || 0;
      const btn = document.getElementById('q-confirm');
      if (btn) {
        const clamped = Math.max(0, Math.min(maxQty, qty));
        btn.disabled = clamped <= 0;
        btn.textContent = confirmLabel(clamped);
      }
    });
    document.querySelectorAll('[data-q-add]').forEach((b) => b.addEventListener('click', () => {
      qty += Number(b.dataset.qAdd);
      syncUi();
    }));
    document.getElementById('q-zero').addEventListener('click', () => { qty = 0; syncUi(); });
    const k1 = document.getElementById('q-keep1');
    if (k1) k1.addEventListener('click', () => { qty = Math.max(0, maxQty - 1); syncUi(); });
    document.getElementById('q-all').addEventListener('click', () => { qty = maxQty; syncUi(); });
  }

  // ---- TAB 5: 更多 (More - minimal + Discord background alerts) ----
  function renderMore() {
    const el = document.getElementById('tab-more');
    const s = state.snapshot;
    const d = s?.discord || { enabled: false, hasWebhook: false, maskedWebhook: '', notifyCombat: true, notifyIdle: true, notifyBankFull: true, notifyFarming: true };
    const dcStatusClass = !d.hasWebhook ? 'muted' : (d.enabled ? 'green' : 'amber');
    const dcStatusText = !d.hasWebhook ? T('未設定', 'Not set') : (d.enabled ? T('已啟用', 'Enabled') : T('已暫停', 'Paused'));

    // The ticket belongs to the computer that serves this page.
    patchHtml(el, `
      ${computersCardHtml()}
      <div class="card ${state.computerUrl ? 'hidden' : ''}">
        <strong>${T('加入主畫面 App', 'Install Home Screen App')}</strong>
        <div class="small muted" style="margin:6px 0 10px">${T('產生專屬綁定票證後，透過 Safari「分享 → 加入主畫面」即可全螢幕開啟，不需重新掃 QR Code。', 'Generates a one-time install ticket so your Home Screen app pairs automatically.')}</div>
        <button type="button" class="pill-btn full" id="pwa-install-btn">${T('產生安裝票證與教學', 'Install as App')}</button>
      </div>
      ${s?.hasActiveCharacter ? renderExtraLevels(s) : ''}
      <div class="card" id="discord-card">
        <div class="row-between">
          <strong>${T('Discord 背景通知', 'Discord Alerts')}</strong>
          <span class="dc-status-pill ${dcStatusClass}" id="discord-status-badge">${esc(dcStatusText)}</span>
        </div>
        <div class="small muted" style="margin:6px 0 10px">
          ${d.hasWebhook
            ? `${T('已綁定', 'Webhook')}: <span style="font-family:monospace">${esc(d.maskedWebhook)}</span>`
            : T('關掉手機頁面也能收到戰鬥危險、角色閒置、倉庫已滿與田地可收穫提醒。', 'Receive alerts on your phone even when this page is closed.')}
        </div>
        <div class="row" style="gap:8px">
          ${d.hasWebhook
            ? `<button type="button" class="pill-btn sm ${d.enabled ? 'on' : ''}" id="discord-quick-toggle">${d.enabled ? 'ON' : 'OFF'}</button>
               <button type="button" class="pill-btn sm grow" id="discord-config-btn">${T('設定', 'Configure')}</button>`
            : `<button type="button" class="pill-btn full" id="discord-config-btn">${T('設定 Webhook', 'Set Up Webhook')}</button>`}
        </div>
      </div>
      <div class="card row-between">
        <div>
          <strong>${T('危險提醒震動', 'Alert Vibration')}</strong>
          <div class="tiny muted">${showsExtra(EXTRA_INFO) ? T('食物耗盡、單擊致死風險、倉庫已滿或模組有重大修正時提醒', 'Vibrate when food runs out, one hit could kill, the bank is full, or the mod has an important fix') : T('倉庫已滿或模組有重大修正時提醒', 'Vibrate when the bank is full or the mod has an important fix')}</div>
        </div>
        <button type="button" class="pill-btn sm ${state.soundEnabled ? 'on' : ''}" id="sound-toggle">${state.soundEnabled ? 'ON' : 'OFF'}</button>
      </div>
      <div class="card row-between">
        <div>
          <strong>${T('介面資訊', 'Connection')}</strong>
          <div class="tiny muted">v${esc(s?.serverVersion || '')} · ${s?.allowControls ? T('已允許控制', 'Controls ON') : T('唯讀模式', 'View Only')} · ${isStandalone() ? 'PWA' : 'Browser'}</div>
        </div>
        <button type="button" class="pill-btn sm" id="reload-btn">${T('重新載入', 'Reload')}</button>
      </div>`);

    el.querySelectorAll('[data-extra-level]').forEach((b) => on(b, 'click', () => chooseExtraLevel(Number(b.dataset.extraLevel))));
    wireComputersCard();
    on(document.getElementById('pwa-install-btn'), 'click', async () => {
      try {
        const res = await apiFetch('/api/auth/pwa-ticket', { method: 'POST', body: '{}' });
        if (res.ok && res.ticket) {
          document.getElementById('pwa-manifest-link').setAttribute('href', `/manifest.webmanifest?ticket=${encodeURIComponent(res.ticket)}`);
          history.replaceState(null, '', `/?pwa_ticket=${encodeURIComponent(res.ticket)}`);
          openModal(T('加入主畫面步驟', 'Add to Home Screen'), `
            <ol style="margin:0;padding-left:18px;line-height:1.8">
              <li>${T('保持此視窗開啟（已完成自動綁定準備）。', 'Keep this page open (install ticket active for 5 min).')}</li>
              <li>${T('點擊 Safari 下方的「分享」按鈕。', 'Tap Safari Share button.')}</li>
              <li>${T('選擇「加入主畫面」→「加入」。', 'Select Add to Home Screen.')}</li>
              <li>${T('之後從主畫面開啟 Melvor2 即可自動連線。', 'Open Melvor2 from your Home Screen!')}</li>
            </ol>`);
        }
      } catch { }
    });
    const dcQuick = document.getElementById('discord-quick-toggle');
    if (dcQuick) {
      on(dcQuick, 'click', async () => {
        await sendCommand({
          action: 'save_discord_settings',
          flag: !d.enabled,
          notifyCombat: d.notifyCombat,
          notifyIdle: d.notifyIdle,
          notifyBankFull: d.notifyBankFull,
          notifyFarming: d.notifyFarming,
        });
      });
    }
    const dcCfg = document.getElementById('discord-config-btn');
    if (dcCfg) on(dcCfg, 'click', openDiscordModal);
    on(document.getElementById('sound-toggle'), 'click', () => {
      state.soundEnabled = !state.soundEnabled;
      localStorage.setItem(STORAGE_SOUND, state.soundEnabled ? '1' : '0');
      renderMore();
    });
    on(document.getElementById('reload-btn'), 'click', () => reopen('stay:' + state.computerUrl));
  }

  function renderExtraLevels(s) {
    const row = (level, title, note) => {
      const selected = s.extraContentLevel === level;
      return `<button type="button" class="level-row ${selected ? 'is-selected' : ''}" role="radio" aria-checked="${selected}" data-extra-level="${level}">
        <span class="level-tag">Lv.${level}</span>
        <span class="grow"><span class="bold">${title}</span><span class="tiny muted level-note">${note}</span></span>
      </button>`;
    };
    return `<div class="card">
      <strong>${T('模組額外內容', 'Extra mod content')}</strong>
      <div class="level-list" role="radiogroup" aria-label="${T('模組額外內容', 'Extra mod content')}">
        ${row(0, T('只有遊戲內容', 'Game only'), T('只顯示遊戲本身提供的內容', 'Only what the game itself provides'))}
        ${row(1, T('加上資訊', 'Add information'), T('食物與閒置提醒、可做數量、產能、倉庫分類、優勢與劣勢姿態', 'Food and idle alerts, how many you can make, gains, bank sorting, best and worst stance'))}
        ${row(2, `${T('加上功能', 'Add features')}${WARN_ICON}`, T('進食策略、自動換食物、食物耗盡時停止、自動選擇姿態、全部收穫、全部澆水、圍欄修理時機與修理、裝備解鎖所需物品；可能影響遊戲玩法', 'Eating strategy, automatic next food, stop without food, automatic stance, harvest all, water all, when to repair enclosures and doing so, equip what an entry needs; can affect gameplay'))}
      </div>
    </div>`;
  }

  async function chooseExtraLevel(level) {
    const s = state.snapshot;
    if (!s || level === s.extraContentLevel) return;
    const strategy = level < EXTRA_FEATURES && s.combat ? modEatModeName(s.combat) : '';
    if (!strategy) { await sendCommand({ action: 'extra_level', level }); return; }
    // The character may be relying on it right now, so say what stops before stopping it.
    openModal(T('停用進食策略？', 'Turn off the eating strategy?'),
      `<p>${T(`目前使用「${strategy}」。切換到 Lv.${level} 後會停用，並立即改回遊戲預設的自動進食。回到 Lv.2 時會自動恢復。`, `"${strategy}" is in use. Lv.${level} turns it off and returns to the game's own auto-eat at once. Going back to Lv.2 restores it.`)}</p>`,
      `<button type="button" class="pill-btn grow" id="level-cancel">${T('取消', 'Cancel')}</button><button type="button" class="pill-btn danger grow" id="level-ok">${T('停用並切換', 'Turn off and switch')}</button>`);
    on(document.getElementById('level-cancel'), 'click', closeModal);
    on(document.getElementById('level-ok'), 'click', () => {
      closeModal();
      sendCommand({ action: 'extra_level', level, flag: true });
    });
  }

  function openDiscordModal() {
    const d = state.snapshot?.discord || { enabled: false, hasWebhook: false, maskedWebhook: '', notifyCombat: true, notifyIdle: true, notifyBankFull: true, notifyFarming: true };
    const placeholder = d.hasWebhook
      ? `${d.maskedWebhook}（${T('留空代表不修改', 'leave blank to keep')}）`
      : 'https://discord.com/api/webhooks/...';

    const body = `
      <ol class="small muted" style="margin:0 0 12px;padding-left:18px;line-height:1.6">
        <li>${T('在 Discord（電腦版）建立自己的私人頻道或伺服器。', 'Create a private channel in desktop Discord.')}</li>
        <li>${T('點「編輯頻道 → 整合 → Webhook → 新建 Webhook」。', 'Go to Edit Channel → Integrations → Webhooks → New Webhook.')}</li>
        <li>${T('按下「複製 Webhook 網址」並貼到下方欄位。', 'Copy Webhook URL and paste it below.')}</li>
        <li>${T('在手機 Discord 長按該頻道 →「通知設定」→ 改為「所有訊息」。', 'In mobile Discord, long-press the channel → Notifications → All Messages.')}</li>
      </ol>
      <input id="dc-url-input" class="dc-url-input" type="url" autocomplete="off" spellcheck="false" placeholder="${esc(placeholder)}" />
      <label class="dc-check-row"><input type="checkbox" id="dc-enable" ${d.hasWebhook ? (d.enabled ? 'checked' : '') : 'checked'} /><span>${T('啟用 Discord 背景推播', 'Enable Discord background alerts')}</span></label>
      <div class="section-label" style="margin-top:10px">${T('通知項目', 'Alert Categories')}</div>
      <label class="dc-check-row"><input type="checkbox" id="dc-combat" ${d.notifyCombat ? 'checked' : ''} /><span>${T('戰鬥危險（缺食物、食物低於 10、單擊致死）', 'Combat danger (no/low food, one-shot risk)')}</span></label>
      <label class="dc-check-row"><input type="checkbox" id="dc-idle" ${d.notifyIdle ? 'checked' : ''} /><span>${T('角色閒置超過 6 秒（材料用完或停止）', 'Character idle > 6s')}</span></label>
      <label class="dc-check-row"><input type="checkbox" id="dc-bank" ${d.notifyBankFull ? 'checked' : ''} /><span>${T('倉庫空間已滿', 'Bank full')}</span></label>
      <label class="dc-check-row"><input type="checkbox" id="dc-farm" ${d.notifyFarming ? 'checked' : ''} /><span>${T('田地可收穫', 'Farming plots ready')}</span></label>
      <div class="tiny muted">${T('模組有重大修正時一律通知。', 'Important fixes to the mod are always announced.')}</div>
      <div class="row" style="margin-top:12px;gap:8px;flex-wrap:wrap">
        <button type="button" class="pill-btn go grow" id="dc-save-btn">${T('儲存設定', 'Save')}</button>
        <button type="button" class="pill-btn grow" id="dc-test-btn">${T('發送測試通知', 'Send Test')}</button>
      </div>
      ${d.hasWebhook ? `<button type="button" class="pill-btn danger full" id="dc-clear-btn" style="margin-top:8px">${T('清除網址', 'Clear Webhook')}</button>` : ''}`;

    openModal(T('Discord 背景通知設定', 'Discord Alert Settings'), body);

    const readForm = () => ({
      webhookUrl: (document.getElementById('dc-url-input')?.value || '').trim(),
      flag: !!document.getElementById('dc-enable')?.checked,
      notifyCombat: !!document.getElementById('dc-combat')?.checked,
      notifyIdle: !!document.getElementById('dc-idle')?.checked,
      notifyBankFull: !!document.getElementById('dc-bank')?.checked,
      notifyFarming: !!document.getElementById('dc-farm')?.checked,
    });

    document.getElementById('dc-save-btn').addEventListener('click', async () => {
      const form = readForm();
      const ok = await sendCommand(Object.assign({ action: 'save_discord_settings' }, form));
      if (ok) closeModal();
    });

    document.getElementById('dc-test-btn').addEventListener('click', async () => {
      const form = readForm();
      await sendCommand({ action: 'test_discord', webhookUrl: form.webhookUrl || undefined });
    });

    const clearBtn = document.getElementById('dc-clear-btn');
    if (clearBtn) {
      clearBtn.addEventListener('click', async () => {
        const ok = await sendCommand({
          action: 'save_discord_settings',
          clearWebhook: true,
          flag: false,
          notifyCombat: true,
          notifyIdle: true,
          notifyBankFull: true,
          notifyFarming: true,
        });
        if (ok) closeModal();
      });
    }
  }

  function wireCommonButtons(container) {
    container.querySelectorAll('[data-action="stop"]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'stop' })));
    container.querySelectorAll('[data-action="eat-once"]').forEach((b) => on(b, 'click', () => sendCommand({ action: 'eat_once', skillId: b.dataset.foodSkill || null })));
    container.querySelectorAll('[data-action="open-food-menu"]').forEach((b) => on(b, 'click', () => openFoodMenu(b)));
    container.querySelectorAll('[data-action="open-eat-menu"]').forEach((b) => on(b, 'click', () => openEatModeMenu(b)));
    container.querySelectorAll('[data-cmd]').forEach((b) => on(b, 'click', () => sendCommand({ action: b.dataset.cmd })));
    container.querySelectorAll('[data-goto]').forEach((b) => on(b, 'click', () => switchTab(b.dataset.goto)));
  }

  // ---- Boot & Polling ----
  if (window.isSecureContext) navigator.serviceWorker?.register('/sw.js').catch(() => { });
  (async () => {
    const authed = await tryBootstrapAuth();
    if (authed) {
      await refreshAll(true);
      fetchTabData(state.tab);
    }
    setInterval(pollSnapshot, 1000);
    setInterval(() => {
      if (state.token && !state.isScrolling && (state.tab === 'skills' || state.tab === 'hub'))
        fetchTabData(state.tab);
    }, 6000);
  })();
})();
