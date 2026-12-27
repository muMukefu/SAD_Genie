/* 一济通 PWA 应用壳：离线只展示壳与断网状态，API 一律走网络。 */
const CACHE_NAME = 'yijitong-shell-v2';
const SHELL_ASSETS = ['/', '/index.html', '/manifest.webmanifest', '/icons/icon-192.png', '/icons/icon-512.png'];

// 首次访问时页面的 JS 和 CSS 可能在 worker 接管前就已加载。
async function cacheShell() {
  const response = await fetch('/shell-assets.json', { cache: 'no-store' });
  if (!response.ok) throw new Error('无法读取应用资源清单');
  const manifest = await response.json();
  const assets = new Set(SHELL_ASSETS);
  for (const entry of Object.values(manifest)) {
    if (entry.file.endsWith('.js') || entry.file.endsWith('.css')) assets.add('/' + entry.file);
    for (const css of entry.css ?? []) assets.add('/' + css);
  }
  const cache = await caches.open(CACHE_NAME);
  await cache.addAll([...assets]);
}

self.addEventListener('install', (event) => {
  event.waitUntil(cacheShell());
});

self.addEventListener('message', (event) => {
  if (event.data?.type === 'SKIP_WAITING') self.skipWaiting();
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((keys) => Promise.all(keys.filter((key) => key !== CACHE_NAME).map((key) => caches.delete(key))))
      .then(() => self.clients.claim()),
  );
});

self.addEventListener('fetch', (event) => {
  const request = event.request;
  if (request.method !== 'GET') return;

  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;
  // API 请求不缓存，也不做离线兜底。
  if (url.pathname.startsWith('/api')) return;

  if (request.mode === 'navigate') {
    event.respondWith(
      fetch(request)
        .then((response) => {
          const copy = response.clone();
          caches.open(CACHE_NAME).then((cache) => cache.put('/index.html', copy)).catch(() => {});
          return response;
        })
        .catch(() => caches.match('/index.html')),
    );
    return;
  }

  event.respondWith(
    caches.match(request).then((cached) => {
      if (cached) return cached;
      return fetch(request)
        .then((response) => {
          if (response.ok && response.type === 'basic') {
            const copy = response.clone();
            caches.open(CACHE_NAME).then((cache) => cache.put(request, copy)).catch(() => {});
          }
          return response;
        })
        .catch(() => Response.error());
    }),
  );
});
