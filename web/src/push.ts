import { api } from './api'

export const pushSupported = () =>
  'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window

function urlBase64ToUint8Array(base64: string) {
  const padding = '='.repeat((4 - (base64.length % 4)) % 4)
  const raw = atob((base64 + padding).replace(/-/g, '+').replace(/_/g, '/'))
  const arr = new Uint8Array(raw.length)
  for (let i = 0; i < raw.length; i++) arr[i] = raw.charCodeAt(i)
  return arr
}

export async function isPushEnabled(): Promise<boolean> {
  if (!pushSupported() || Notification.permission !== 'granted') return false
  const reg = await navigator.serviceWorker.getRegistration()
  return !!(await reg?.pushManager.getSubscription())
}

export async function enablePush(code: string) {
  if (!pushSupported()) throw new Error('Ta przeglądarka nie obsługuje powiadomień. Na iPhonie dodaj aplikację do ekranu głównego (Udostępnij → Do ekranu początk.).')
  const perm = await Notification.requestPermission()
  if (perm !== 'granted') throw new Error('Nie zezwolono na powiadomienia.')
  const reg = await navigator.serviceWorker.ready
  const { publicKey } = await api.vapid()
  let sub = await reg.pushManager.getSubscription()
  if (!sub) sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: urlBase64ToUint8Array(publicKey) })
  await api.pushSubscribe(code, sub.toJSON())
}

export async function disablePush(code: string) {
  const reg = await navigator.serviceWorker.getRegistration()
  const sub = await reg?.pushManager.getSubscription()
  if (sub) {
    await api.pushUnsubscribe(code, sub.endpoint).catch(() => {})
    await sub.unsubscribe()
  }
}
