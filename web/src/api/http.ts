/**
 * Thin fetch wrapper for the HCM API.
 * - Access token lives in memory only; the refresh token is an HttpOnly cookie scoped to /api/v1/auth.
 * - A 401 triggers one silent refresh (shared between concurrent callers) and a retry.
 * - Errors are RFC 7807 problem details, surfaced as ApiError.
 */
import { i18n } from '@/i18n'
export class ApiError extends Error {
  constructor(
    public status: number,
    message: string,
    public code?: string,
    public errors?: Record<string, string[]>,
    public traceId?: string
  ) {
    super(message)
  }
  get fieldErrors(): Record<string, string> {
    const out: Record<string, string> = {}
    for (const [k, v] of Object.entries(this.errors ?? {})) out[k.charAt(0).toLowerCase() + k.slice(1)] = v[0]
    return out
  }
}

export interface AuthTokens { accessToken: string; accessTokenExpiresAt: string }

const BASE = '/api/v1'
const TENANT_KEY = 'hcm.tenant'
const COMPANY_KEY = 'hcm.company'
let accessToken: string | null = null
let refreshing: Promise<boolean> | null = null
let onUnauthenticated: (() => void) | null = null

export const auth = {
  get token() { return accessToken },
  set(tokens: AuthTokens | null) { accessToken = tokens?.accessToken ?? null },
  onUnauthenticated(cb: () => void) { onUnauthenticated = cb },
  get tenant(): string | null { return resolveTenantFromHost() ?? localStorage.getItem(TENANT_KEY) },
  setTenant(subdomain: string | null) {
    if (subdomain) localStorage.setItem(TENANT_KEY, subdomain.toLowerCase())
    else localStorage.removeItem(TENANT_KEY)
  },
  /** Company picked in the top-bar switcher, per tenant and user; sent as X-Legal-Entity so lists show only that company. */
  companyKey(userId: string | undefined) { return `${COMPANY_KEY}:${this.tenant ?? ''}:${userId ?? ''}` },
  company: null as string | null
}

declare global {
  interface Window { __HCM_CONFIG__?: { baseDomains?: string[] } }
}

/**
 * acme.workive.example → "acme", only when the host is a sub-domain of one of the server's base domains (App:BaseDomains,
 * published by /api/v1/public/app-config.js). Any other host, such as a hosting provider's own domain, carries no tenant.
 */
export function resolveTenantFromHost(host = location.hostname, baseDomains = window.__HCM_CONFIG__?.baseDomains): string | null {
  const h = host.toLowerCase()
  for (const base of baseDomains ?? []) {
    const b = base.toLowerCase()
    if (!h.endsWith('.' + b)) continue
    const label = h.slice(0, -(b.length + 1))
    return label.includes('.') || ['www', 'app', 'api'].includes(label) ? null : label
  }
  return null
}

/** Sign-in page where any organization can be entered: on acme.workive.example that is the base domain's. */
export function loginAddress(location: Pick<Location, 'protocol' | 'hostname' | 'port'> = window.location, baseDomains = window.__HCM_CONFIG__?.baseDomains): string {
  const tenant = resolveTenantFromHost(location.hostname, baseDomains)
  if (!tenant) return '/login'
  return `${location.protocol}//${location.hostname.slice(tenant.length + 1)}${location.port ? `:${location.port}` : ''}/login`
}

export async function refreshSession(): Promise<boolean> {
  if (!refreshing) {
    refreshing = (async () => {
      try {
        const res = await fetch(`${BASE}/auth/refresh`, { method: 'POST', credentials: 'include', headers: { 'Content-Type': 'application/json' }, body: '{}' })
        if (!res.ok) { accessToken = null; return false }
        const body = await res.json()
        accessToken = body?.tokens?.accessToken ?? null
        return !!accessToken
      } catch {
        return false
      } finally {
        setTimeout(() => (refreshing = null), 0)
      }
    })()
  }
  return refreshing
}

export type Query = Record<string, unknown>

function qs(query?: Query): string {
  if (!query) return ''
  const p = new URLSearchParams()
  for (const [k, v] of Object.entries(query)) {
    if (v === undefined || v === null || v === '') continue
    if (Array.isArray(v)) { if (v.length) p.set(k, v.join(',')) }
    else if (v instanceof Date) p.set(k, v.toISOString())
    // Nested records (PageRequest, filters) are bound by the API from flat keys.
    else if (typeof v === 'object') for (const [ik, iv] of Object.entries(v as object)) { if (iv !== undefined && iv !== null && iv !== '') p.set(ik, String(iv)) }
    else p.set(k, String(v))
  }
  const s = p.toString()
  return s ? `?${s}` : ''
}

interface RequestOptions { query?: Query; body?: unknown; raw?: boolean; signal?: AbortSignal; retry?: boolean }

async function request<T>(method: string, path: string, opts: RequestOptions = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json', 'X-Culture': i18n.global.locale.value }
  const tenant = auth.tenant
  if (tenant) headers['X-Tenant'] = tenant
  if (auth.company) headers['X-Legal-Entity'] = auth.company
  if (accessToken) headers.Authorization = `Bearer ${accessToken}`
  let body: BodyInit | undefined
  if (opts.body instanceof FormData) body = opts.body
  else if (opts.body !== undefined) { headers['Content-Type'] = 'application/json'; body = JSON.stringify(opts.body) }

  const res = await fetch(`${BASE}${path}${qs(opts.query)}`, { method, headers, body, credentials: 'include', signal: opts.signal })
  if (res.status === 401 && opts.retry !== false && !path.startsWith('/auth/')) {
    if (await refreshSession()) return request<T>(method, path, { ...opts, retry: false })
    onUnauthenticated?.()
  }
  if (!res.ok) throw await toError(res)
  if (opts.raw) return res as unknown as T
  // null, not undefined: callers use `attempt(...) !== undefined` to tell success from failure.
  if (res.status === 204) return null as T
  const type = res.headers.get('content-type') ?? ''
  if (type.includes('json')) return (await res.json()) as T
  return (await res.text()) as unknown as T
}

async function toError(res: Response): Promise<ApiError> {
  try {
    const p = await res.json()
    return new ApiError(res.status, p.title ?? p.detail ?? res.statusText, p.code, p.errors, p.traceId)
  } catch {
    return new ApiError(res.status, res.status === 429 ? 'Too many requests — please wait a moment.' : res.statusText || 'Request failed')
  }
}

export const http = {
  get: <T>(path: string, query?: Query, signal?: AbortSignal) => request<T>('GET', path, { query, signal }),
  post: <T = void>(path: string, body?: unknown, query?: Query) => request<T>('POST', path, { body: body ?? {}, query }),
  put: <T = void>(path: string, body?: unknown) => request<T>('PUT', path, { body: body ?? {} }),
  patch: <T = void>(path: string, body?: unknown) => request<T>('PATCH', path, { body: body ?? {} }),
  delete: <T = void>(path: string, query?: Query) => request<T>('DELETE', path, { query }),
  upload: <T>(path: string, file: File, fields: Record<string, string> = {}) => {
    const fd = new FormData()
    fd.append('file', file)
    for (const [k, v] of Object.entries(fields)) fd.append(k, v)
    return request<T>('POST', path, { body: fd })
  },
  /** Downloads a file response (GET or POST) and hands it to the browser. */
  async download(path: string, opts: { method?: 'GET' | 'POST'; body?: unknown; query?: Query; fileName?: string } = {}) {
    const res = await request<Response>(opts.method ?? 'GET', path, { body: opts.body, query: opts.query, raw: true })
    const blob = await res.blob()
    const disposition = res.headers.get('content-disposition') ?? ''
    const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition)
    const name = opts.fileName ?? (match ? decodeURIComponent(match[1]) : 'download')
    const url = URL.createObjectURL(blob)
    const a = Object.assign(document.createElement('a'), { href: url, download: name })
    document.body.appendChild(a)
    a.click()
    a.remove()
    setTimeout(() => URL.revokeObjectURL(url), 10_000)
  },
  /** Fetches a protected file as an object URL (e.g. for <img> previews). */
  async objectUrl(path: string): Promise<string> {
    const res = await request<Response>('GET', path, { raw: true })
    return URL.createObjectURL(await res.blob())
  }
}
