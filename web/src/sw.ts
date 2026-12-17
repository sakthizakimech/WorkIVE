/// <reference lib="webworker" />
import { clientsClaim } from 'workbox-core'
import { cleanupOutdatedCaches, createHandlerBoundToURL, precacheAndRoute } from 'workbox-precaching'
import { NavigationRoute, registerRoute } from 'workbox-routing'
import { NetworkFirst, StaleWhileRevalidate } from 'workbox-strategies'
import { ExpirationPlugin } from 'workbox-expiration'

declare let self: ServiceWorkerGlobalScope

// A new version takes over open pages at once (the page then reloads itself), so nobody is left on an outdated build.
self.skipWaiting()
clientsClaim()
cleanupOutdatedCaches()
precacheAndRoute(self.__WB_MANIFEST)

// App shell for client-side routes; API, hubs, docs and health stay on the network.
registerRoute(new NavigationRoute(createHandlerBoundToURL('/index.html'), { denylist: [/^\/api\//, /^\/hubs\//, /^\/scalar/, /^\/openapi/, /^\/health/, /^\/jobs/] }))

// Read-mostly self-service data is available offline (last known values).
registerRoute(
  ({ url, request }) => request.method === 'GET' && /^\/api\/v1\/(me|me\/attendance\/today|me\/holidays\/\d+|me\/payslips|leave\/types|notifications\/announcements\/feed)$/.test(url.pathname),
  new NetworkFirst({ cacheName: 'api-selfservice', networkTimeoutSeconds: 4, plugins: [new ExpirationPlugin({ maxEntries: 50, maxAgeSeconds: 7 * 24 * 3600 })] })
)
registerRoute(({ url }) => url.pathname.startsWith('/api/v1/public/'), new StaleWhileRevalidate({ cacheName: 'api-public' }))

self.addEventListener('push', event => {
  let data: { title?: string; body?: string; url?: string } = {}
  try { data = event.data?.json() ?? {} } catch { data = { body: event.data?.text() } }
  event.waitUntil(self.registration.showNotification(data.title ?? 'WorkIVE', {
    body: data.body, icon: '/icon-192.png', badge: '/icon-192.png', data: { url: data.url ?? '/' }
  }))
})

self.addEventListener('notificationclick', event => {
  event.notification.close()
  const url = (event.notification.data?.url as string) ?? '/'
  event.waitUntil((async () => {
    const all = await self.clients.matchAll({ type: 'window', includeUncontrolled: true })
    const existing = all.find(c => new URL(c.url).origin === self.location.origin)
    if (existing) { await existing.focus(); (existing as WindowClient).navigate(url) } else await self.clients.openWindow(url)
  })())
})
