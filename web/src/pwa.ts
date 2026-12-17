import { registerSW } from 'virtual:pwa-register'
import { offlinePunches } from '@/utils/offlinePunches'

/** Registers the service worker (offline shell, push notifications) and replays offline punches on reconnect. */
export function registerServiceWorker() {
  if (import.meta.env.DEV || !('serviceWorker' in navigator)) return
  // On a first visit there is no old version to replace, so taking control must not reload the page.
  const hadController = !!navigator.serviceWorker.controller
  registerSW({ immediate: true })
  // When a new version takes control of this page, load it, so an old cached copy never keeps running.
  let reloaded = false
  navigator.serviceWorker.addEventListener('controllerchange', () => {
    if (reloaded || !hadController) return
    reloaded = true
    window.location.reload()
  })
  window.addEventListener('online', () => { offlinePunches.sync().catch(() => undefined) })
}

function urlBase64ToUint8Array(base64: string) {
  const padding = '='.repeat((4 - (base64.length % 4)) % 4)
  const raw = atob((base64 + padding).replace(/-/g, '+').replace(/_/g, '/'))
  return Uint8Array.from([...raw].map(c => c.charCodeAt(0)))
}

/** Subscribes this device to Web Push; returns the subscription JSON for the API, or null when unsupported/denied. */
export async function subscribePush(vapidPublicKey: string): Promise<PushSubscriptionJSON | null> {
  if (!('serviceWorker' in navigator) || !('PushManager' in window)) return null
  if ((await Notification.requestPermission()) !== 'granted') return null
  const reg = await navigator.serviceWorker.ready
  const sub = (await reg.pushManager.getSubscription()) ?? (await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: urlBase64ToUint8Array(vapidPublicKey) }))
  return sub.toJSON()
}
