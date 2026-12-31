// Keeps a copy of the page on the phone, so the Home Screen app still opens and can switch to
// another computer while the one it was installed from is off. Browsers only run this over HTTPS.
//
// The copy is always the newest page of any computer the phone uses. The game usually runs on one computer at a
// time, so the one the app was installed from may be the last to be updated, or be off when the others are.
'use strict';

const CACHE = 'm2r-shell';
const INFO = '/page.json'; // { version, id, files }, stored last: a copy without it is incomplete or from an old mod.
const ANSWER_MS = 2500;
const DOWNLOAD_MS = 15000;

function compareVersions(a, b) {
  const [x, y] = [a, b].map((v) => String(v).split('.').map(Number));
  for (let i = 0; i < 3; i++) if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) - (y[i] || 0);
  return 0;
}

// Copies the page of the computer at base ('' is the one the app was installed from) unless the copy is newer.
// On the same version the copy stays too, except when replaceSame is set: the two may be different test builds.
async function copyPage(base, replaceSame) {
  const giveUp = new AbortController();
  let timer = setTimeout(() => giveUp.abort(), ANSWER_MS);
  const get = async (path) => {
    const res = await fetch(base + path, { cache: 'no-store', signal: giveUp.signal });
    if (!res.ok) throw new Error(`${path}: ${res.status}`);
    return res;
  };
  const files = [];
  const cache = await caches.open(CACHE);
  let info;
  try {
    info = await (await get(INFO)).json();
    const copy = await (await cache.match(INFO))?.json();
    if (copy) {
      const newer = compareVersions(info.version, copy.version);
      if (info.id === copy.id || newer < 0 || (newer === 0 && !replaceSame)) return;
    }
    // The computer is on, so allow for a slow link.
    clearTimeout(timer);
    timer = setTimeout(() => giveUp.abort(), DOWNLOAD_MS);
    // One at a time, each read to its end: held-open answers can block the next request.
    for (const path of info.files) {
      const res = await get(path);
      files.push([path, new Response(await res.blob(), { headers: { 'Content-Type': res.headers.get('Content-Type') } })]);
    }
  } finally {
    clearTimeout(timer);
  }
  await cache.delete(INFO);
  for (const [path, body] of files) await cache.put(path, body);
  await cache.put(INFO, new Response(JSON.stringify(info), { headers: { 'Content-Type': 'application/json' } }));
}

self.addEventListener('install', (e) => {
  self.skipWaiting();
  e.waitUntil(copyPage('', false));
});
self.addEventListener('activate', (e) => e.waitUntil(self.clients.claim()));

// The page found that the computer in use has another page (see checkPage in app.js).
self.addEventListener('message', (e) => {
  if (e.data?.copyPageFrom == null) return;
  e.waitUntil(copyPage(e.data.copyPageFrom, true).then(() => true, () => false).then((ok) => e.ports[0].postMessage(ok)));
});

self.addEventListener('fetch', (e) => {
  const url = new URL(e.request.url);
  if (e.request.method !== 'GET' || url.origin !== location.origin) return;
  if (url.pathname.startsWith('/api/') || url.pathname === INFO) return;
  e.respondWith((async () => {
    if (e.request.mode === 'navigate') await copyPage('', false).catch(() => { });
    const cache = await caches.open(CACHE);
    return (await cache.match(url.pathname)) || fetch(e.request);
  })());
});
