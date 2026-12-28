/// <reference lib="webworker" />
import { cleanupOutdatedCaches, precacheAndRoute } from 'workbox-precaching'

declare const self: ServiceWorkerGlobalScope & { __WB_MANIFEST: Array<{ url: string; revision: string | null }> }

cleanupOutdatedCaches()
precacheAndRoute(self.__WB_MANIFEST)

self.addEventListener('install', () => { self.skipWaiting() })
self.addEventListener('activate', e => { e.waitUntil(self.clients.claim()) })

self.addEventListener('push', e => {
  let data: { title?: string; body?: string; url?: string } = {}
  try { data = e.data?.json() ?? {} } catch { data = { body: e.data?.text() } }
  e.waitUntil(self.registration.showNotification(data.title ?? 'DJoin', {
    body: data.body ?? '',
    icon: '/icons/icon-192.png',
    badge: '/icons/icon-192.png',
    tag: 'djoin',
    data: { url: data.url ?? '/' }
  }))
})

self.addEventListener('notificationclick', e => {
  e.notification.close()
  const url = (e.notification.data?.url as string) ?? '/'
  e.waitUntil((async () => {
    const all = await self.clients.matchAll({ type: 'window', includeUncontrolled: true })
    const existing = all.find(c => new URL(c.url).pathname.startsWith(url))
    if (existing) return existing.focus()
    return self.clients.openWindow(url)
  })())
})

