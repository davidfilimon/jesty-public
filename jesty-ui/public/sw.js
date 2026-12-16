// Keeps the app shell on the device so the web build still opens with no
// connection. API calls are never cached: they either reach the server or fail,
// and the app then falls back to the playlists downloaded for offline use.

const shellCache = 'jesty-shell-v1'
const shellFiles = ['/', '/index.html', '/favicon.svg']

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches
      .open(shellCache)
      .then((cache) => cache.addAll(shellFiles))
      .catch(() => undefined)
      .then(() => self.skipWaiting()),
  )
})

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((names) => Promise.all(
        // Only the app shell caches are ours to replace. Offline audio, covers and
        // avatars live in their own caches and must survive a service worker
        // update, otherwise the library still says "downloaded" but the audio is
        // gone.
        names
          .filter((name) => name.startsWith('jesty-shell-') && name !== shellCache)
          .map((name) => caches.delete(name)),
      ))
      .then(() => self.clients.claim()),
  )
})

self.addEventListener('fetch', (event) => {
  const request = event.request
  if (request.method !== 'GET') return

  const url = new URL(request.url)
  if (url.origin !== self.location.origin) return
  if (
    url.pathname.startsWith('/api/')
    || url.pathname.startsWith('/__')
    || url.pathname === '/admin'
    || url.pathname.startsWith('/admin/')
    || url.pathname === '/health'
  ) return

  if (request.mode === 'navigate') {
    event.respondWith(
      fetch(request)
        .then((response) => {
          // Only a real page may replace the cached shell; a 500/502 from a
          // restarting server must not be served as the app on the next launch.
          if (response.ok) {
            const copy = response.clone()
            caches.open(shellCache).then((cache) => cache.put('/index.html', copy)).catch(() => undefined)
          }
          return response
        })
        .catch(() => caches.match('/index.html').then((cached) => cached ?? Response.error())),
    )
    return
  }

  event.respondWith(
    caches.match(request).then((cached) => {
      if (cached) return cached
      return fetch(request).then((response) => {
        if (response.ok) {
          const copy = response.clone()
          caches.open(shellCache).then((cache) => cache.put(request, copy)).catch(() => undefined)
        }
        return response
      })
    }),
  )
})
