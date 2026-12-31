// Keeps a copy of the page on the phone, so the Home Screen app still opens and can switch to
// another computer while the one it was installed from is off. Browsers only run this over HTTPS.
'use strict';

const CACHE = 'm2r-shell';
const SHELL = ['/', '/styles.css', '/app.js', '/app-icon-180.png'];
const ANSWER_MS = 2500;
const DOWNLOAD_MS = 15000;

// Stores the files together, so the page never mixes two versions of the mod.
async function refreshShell() {
  const giveUp = new AbortController();
  let timer = setTimeout(() => giveUp.abort(), ANSWER_MS);
  const copies = [];
  try {
    // One at a time, each read to its end: held-open answers can block the next request.
    for (const path of SHELL) {
      const res = await fetch(path, { cache: 'no-store', signal: giveUp.signal });
      if (!res.ok) throw new Error(`${path}: ${res.status}`);
      if (path === SHELL[0]) {
        // The computer is on, so allow for a slow link.
        clearTimeout(timer);
        timer = setTimeout(() => giveUp.abort(), DOWNLOAD_MS);
      }
      copies.push(new Response(await res.blob(), { headers: { 'Content-Type': res.headers.get('Content-Type') } }));
    }
  } finally {
    clearTimeout(timer);
  }
  const cache = await caches.open(CACHE);
  await Promise.all(SHELL.map((path, i) => cache.put(path, copies[i])));
}

self.addEventListener('install', (e) => {
  self.skipWaiting();
  e.waitUntil(refreshShell());
});
self.addEventListener('activate', (e) => e.waitUntil(self.clients.claim()));

self.addEventListener('fetch', (e) => {
  const url = new URL(e.request.url);
  if (e.request.method !== 'GET' || url.origin !== location.origin || !SHELL.includes(url.pathname)) return;
  e.respondWith((async () => {
    if (e.request.mode === 'navigate') await refreshShell().catch(() => { });
    const cache = await caches.open(CACHE);
    return (await cache.match(url.pathname)) || fetch(e.request);
  })());
});
