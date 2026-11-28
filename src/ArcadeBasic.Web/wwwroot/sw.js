// The service worker behind the installed IDE (manifest.webmanifest): it keeps what the
// page loads, so a program can be written and run with no connection. Pages are fetched
// from the network first, revalidating the copy the browser still holds, so a new deploy
// shows up on the next load; the cache answers when the network can't, and the app shell
// answers a page that was never loaded before.
//
// The .NET runtime is a set of files whose names change with a build (_framework/…). The
// page hands over what it loaded the first time it opens (main.js's "warm" message), the
// fetch handler caches each file as it's asked for later, and the newest KEEP_FRAMEWORK are
// kept so earlier builds don't pile up. Exports are fetched to be packaged, not played
// here: player/ and desktop/ are left out, and so is anything too big to be part of the
// app. A cache that can't be written never costs the page a response.

const CACHE = 'arcade-basic-v2';
const PREFIX = 'arcade-basic-';            // (this origin may hold other apps' caches too)
const SHELL = ['./', './main.js', './style.css', './pad.css', './manifest.webmanifest',
               './icon-192.png', './icon-512.png'];
const KEEP_FRAMEWORK = 160;
const KEEP_URLS = 400;                     // (a page's warm list: more than the runtime has)
const KEEP_BYTES = 8 * 1024 * 1024;        // (bigger than any runtime file: an export)
const EXPORTED = /\/(?:player|desktop)\//; // (File → Export fetches these to zip, not to play)

self.addEventListener('install', event => {
  event.waitUntil((async () => {
    const cache = await caches.open(CACHE).catch(() => null);
    if (cache) await Promise.allSettled(SHELL.map(url => cache.add(fresh(url))));   // (one missing can't stop the rest)
    await self.skipWaiting();
  })());
});

self.addEventListener('activate', event => {
  event.waitUntil((async () => {
    for (const name of await caches.keys())
      if (name.startsWith(PREFIX) && name !== CACHE) await caches.delete(name);
    await self.clients.claim();
  })());
});

// The page says what it fetched (main.js): keep what isn't in the cache yet, the .NET
// runtime above all — the first visit loads it before this worker controls the page.
self.addEventListener('message', event => {
  const data = event.data;
  if (data?.type !== 'warm' || !Array.isArray(data.urls)) return;
  event.waitUntil((async () => {
    const cache = await caches.open(CACHE).catch(() => null);
    if (!cache) return;
    const origin = self.location.origin;
    const urls = [...new Set(data.urls)].filter(url => {
      try {
        const parsed = new URL(url, self.registration.scope);
        return parsed.origin === origin && /^https?:$/.test(parsed.protocol) && !EXPORTED.test(parsed.pathname);
      } catch { return false; }
    }).slice(0, KEEP_URLS);
    await Promise.allSettled(urls.map(url => ensure(cache, url)));
    await prune(cache);
  })());
});

/** A request for `url` that asks the server whether the browser's copy is still current,
 *  rather than taking its HTTP cache's word for it (GitHub Pages keeps one for 10 minutes). */
function fresh(url) {
  return new Request(new URL(url, self.registration.scope), { cache: 'no-cache' });
}

/** The cached copy of `url`, fetching and keeping one if there isn't; null if it can't
 *  (or if it turns out to be an export, which the offline copy leaves out). */
async function ensure(cache, url) {
  const request = fresh(url);
  const hit = await cache.match(request).catch(() => null);
  if (hit) return hit;
  try {
    const response = await fetch(request);
    if (!response.ok || response.redirected || !worthKeeping(new URL(request.url), response)) return null;
    await cache.put(request, response.clone());
    return response;
  } catch { return null; }
}

self.addEventListener('fetch', event => {
  const request = event.request;
  if (request.method !== 'GET' || request.headers.has('range')) return;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;
  if (url.pathname.endsWith('/results')) return;     // (the benchmarks and self-tests post here)
  event.respondWith(respond(request));
});

async function respond(request) {
  const cache = await caches.open(CACHE).catch(() => null);
  try {
    const response = await fetch(request, { cache: 'no-cache' });
    if (cache && response.ok && !response.redirected && worthKeeping(new URL(request.url), response)) {
      // A copy is a bonus: if Cache Storage is full or unavailable, the page still gets
      // the response it just fetched.
      try {
        await cache.put(request, response.clone());
        if (new URL(request.url).pathname.includes('/_framework/')) await prune(cache);
      } catch { /* (the cache couldn't take it: fine) */ }
    }
    return response;
  } catch (error) {
    if (cache) {
      const cached = (await cache.match(request).catch(() => null))
        ?? (await cache.match(request, { ignoreSearch: true }).catch(() => null));
      if (cached) return cached;
      if (request.mode === 'navigate') {
        const shell = (await cache.match('./index.html').catch(() => null))
          ?? (await cache.match('./').catch(() => null));
        if (shell) return shell;
      }
    }
    throw error;
  }
}

/** Whether a response belongs in the offline copy of the app: exported players are fetched
 *  only to put in a zip, and are far too big to keep. */
function worthKeeping(url, response) {
  if (EXPORTED.test(url.pathname)) return false;
  const size = Number(response.headers.get('content-length'));
  return !(size > KEEP_BYTES);
}

/** Keep the newest `KEEP_FRAMEWORK` runtime files, so earlier builds' aren't kept forever. */
async function prune(cache) {
  const keys = await cache.keys();
  const framework = keys.filter(request => new URL(request.url).pathname.includes('/_framework/'));
  for (const request of framework.slice(0, Math.max(0, framework.length - KEEP_FRAMEWORK))) await cache.delete(request);
}
