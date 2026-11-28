// The service worker behind the installed IDE (manifest.webmanifest): it keeps what the
// page loads, so a program can be written and run with no connection. Pages are fetched
// from the network first, so a new deploy shows up on the next load; the cache answers
// when the network can't, and the app shell answers a page that was never loaded before.
//
// The .NET runtime is a set of files whose names change with a build (_framework/…). The
// page hands over what it loaded the first time it opens (main.js's "warm" message), the
// fetch handler caches each file as it's asked for later, and the number kept is capped so
// old builds don't pile up. A cache that can't be written never costs the page a response.

const CACHE = 'arcade-basic-v1';
const PREFIX = 'arcade-basic-';            // (this origin may hold other apps' caches too)
const SHELL = ['./index.html', './manifest.webmanifest', './icon-192.png', './icon-512.png'];
const KEEP_FRAMEWORK = 160;
const KEEP_URLS = 400;                     // (a page's warm list: more than the runtime has)

self.addEventListener('install', event => {
  event.waitUntil((async () => {
    const cache = await caches.open(CACHE).catch(() => null);
    if (cache) await Promise.allSettled(SHELL.map(url => cache.add(url)));   // (one missing can't stop the rest)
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
        const parsed = new URL(url, self.location.href);
        return parsed.origin === origin && /^https?:$/.test(parsed.protocol);
      } catch { return false; }
    }).slice(0, KEEP_URLS);
    await Promise.allSettled(urls.map(url => ensure(cache, url)));
    await warmFromBoot(cache);
  })());
});

/** The cached copy of `url`, fetching and keeping one if there isn't; null if it can't. */
async function ensure(cache, url) {
  const hit = await cache.match(url).catch(() => null);
  if (hit) return hit;
  try { await cache.add(url); } catch { return null; }
  return cache.match(url).catch(() => null);
}

/** Cache what the .NET boot manifest lists — the runtime and its assemblies — so the
 *  offline boot doesn't depend on the page's resource list having caught every file. The
 *  manifest is `{ resources: { assembly: { name: "sha256-…" }, runtime: … } }` (and has a
 *  `hash` of its own, which isn't a file). */
async function warmFromBoot(cache) {
  const boot = await ensure(cache, './_framework/blazor.boot.json');
  if (!boot) return;
  let names;
  try {
    const config = await boot.clone().json();
    const files = new Set();
    const walk = value => {
      if (Array.isArray(value)) { for (const child of value) walk(child); return; }
      if (!value || typeof value !== 'object') return;
      for (const [name, child] of Object.entries(value)) {
        if (typeof child === 'string' && /^sha(256|384|512)-/.test(child)) {
          if (name !== 'hash') files.add(name);
        } else walk(child);
      }
    };
    walk(config.resources ?? config);
    names = [...files];
  } catch { return; }
  await Promise.allSettled(names.map(name => ensure(cache, `./_framework/${name}`)));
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
    const response = await fetch(request);
    if (cache && response.ok && !response.redirected) {
      // A copy is a bonus: if Cache Storage is full or unavailable, the page still gets
      // the response it just fetched.
      try {
        await cache.put(request, response.clone());
        if (new URL(request.url).pathname.endsWith('/_framework/blazor.boot.json')) await prune(cache);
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

/** Keep the newest `KEEP_FRAMEWORK` runtime files, so earlier builds' aren't kept forever. */
async function prune(cache) {
  const keys = await cache.keys();
  const framework = keys.filter(request => new URL(request.url).pathname.includes('/_framework/'));
  for (const request of framework.slice(0, Math.max(0, framework.length - KEEP_FRAMEWORK))) await cache.delete(request);
}
