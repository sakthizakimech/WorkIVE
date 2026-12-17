import { ApiError } from '@/api/http'

/** Sends browser errors to the server log (POST /api/v1/public/client-errors), at most 10 per page load and each once. */
const seen = new Set<string>()
let sent = 0

export function reportError(error: unknown, source: string) {
  if (import.meta.env.DEV || sent >= 10) return
  const e = error instanceof Error ? error : new Error(typeof error === 'string' ? error : JSON.stringify(error ?? null))
  const key = `${source}|${e.message}`
  if (seen.has(key)) return
  seen.add(key)
  sent++
  const body = JSON.stringify({ message: e.message || String(error), stack: e.stack ?? null, url: location.pathname, source, build: import.meta.env.VITE_BUILD ?? null })
  try {
    if (!navigator.sendBeacon?.('/api/v1/public/client-errors', new Blob([body], { type: 'application/json' })))
      void fetch('/api/v1/public/client-errors', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body, keepalive: true }).catch(() => {})
  } catch { /* reporting must never throw */ }
}

export function installErrorReporting() {
  window.addEventListener('error', ev => reportError(ev.error ?? ev.message, 'window'))
  window.addEventListener('unhandledrejection', ev => {
    // API errors are shown to the user and logged by the server already.
    if (ev.reason instanceof ApiError) return
    reportError(ev.reason, 'promise')
  })
}
