import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { auth, http, refreshSession, ApiError } from '@/api/http'
import type { LoginResult, Me, MenuNode, TenantChoice } from '@/api/types'

export interface MyCompany { id: string; code: string; name: string; countryCode: string; parentId: string | null; depth: number }
import { i18n, setLanguage, type Lang } from '@/i18n'

export type LoginOutcome =
  | { kind: 'ok' }
  | { kind: 'mfa'; challenge: string }
  | { kind: 'tenants'; tenants: TenantChoice[] }
  | { kind: 'error'; code: string; message?: string }

function platformMenu(): MenuNode[] {
  const t = i18n.global.t
  const item = (key: string, icon: string, route: string, order: number): MenuNode =>
    ({ id: key, key, label: t(`nav.${key}`), icon, accentColor: null, route, order, showInMobileTabBar: true, children: [] })
  return [item('tenants', 'pi pi-building', '/platform/tenants', 1), item('plans', 'pi pi-tags', '/platform/plans', 2), item('metrics', 'pi pi-chart-bar', '/platform/metrics', 3)]
}

export const useSession = defineStore('session', () => {
  const me = ref<Me | null>(null)
  const ready = ref(false)
  const mustChangePassword = ref(false)

  const isAuthenticated = computed(() => !!me.value)
  const permissions = computed(() => new Set(me.value?.permissions ?? []))
  const modules = computed(() => new Set(me.value?.modules ?? []))
  /** A platform administrator signed in without an organization: only the platform pages apply. */
  const platformOnly = computed(() => !!me.value?.isPlatformAdmin && !me.value.tenantId)
  const menu = computed<MenuNode[]>(() => platformOnly.value ? platformMenu() : me.value?.menu ?? [])
  const flatMenu = computed(() => {
    const out: MenuNode[] = []
    const walk = (n: MenuNode[]) => n.forEach(x => { out.push(x); walk(x.children) })
    walk(menu.value)
    return out
  })

  /** True when the user holds any of the permissions (tenant admins hold all tenant permissions). */
  function can(...perms: string[]): boolean {
    if (!me.value) return false
    if (perms.length === 0) return true
    return perms.some(p => permissions.value.has(p))
  }
  const hasModule = (m: string) => modules.value.has(m)
  const hasFeature = (f: string) => !!me.value?.features.includes(f)

  /** Companies offered in the top-bar switcher, parent first. */
  const companies = ref<MyCompany[]>([])
  const company = ref<string | null>(null)
  async function loadCompanies() {
    if (!me.value?.tenantId) { companies.value = []; company.value = auth.company = null; return }
    companies.value = await http.get<MyCompany[]>('/me/companies').catch(() => [])
    const stored = localStorage.getItem(auth.companyKey(me.value.userId))
    company.value = auth.company = stored && companies.value.some(c => c.id === stored) ? stored : null
  }
  function setCompany(id: string | null) {
    company.value = auth.company = id
    const key = auth.companyKey(me.value?.userId)
    if (id) localStorage.setItem(key, id); else localStorage.removeItem(key)
  }

  async function loadMe() {
    me.value = await http.get<Me>('/me')
    await loadCompanies()
    if (me.value.culture === 'ar' || me.value.culture === 'en') {
      const stored = localStorage.getItem('hcm.lang')
      if (!stored) setLanguage(me.value.culture as Lang)
    }
  }

  /** Restores a session from the refresh cookie on page load. */
  async function bootstrap() {
    if (ready.value) return
    try {
      if (await refreshSession()) await loadMe()
    } catch {
      me.value = null
    } finally {
      ready.value = true
    }
  }

  async function handleResult(result: LoginResult): Promise<LoginOutcome> {
    if (result.succeeded && result.tokens) {
      auth.set(result.tokens)
      mustChangePassword.value = result.mustChangePassword
      await loadMe()
      return { kind: 'ok' }
    }
    if (result.requiresMfa && result.mfaChallengeToken) return { kind: 'mfa', challenge: result.mfaChallengeToken }
    if (result.error === 'select_tenant' && result.tenants) return { kind: 'tenants', tenants: result.tenants }
    return { kind: 'error', code: result.error ?? 'invalid_credentials' }
  }

  async function call(path: string, body: unknown): Promise<LoginOutcome> {
    try {
      return await handleResult(await http.post<LoginResult>(path, body))
    } catch (e) {
      if (e instanceof ApiError) {
        // Failed sign-ins come back as LoginResult bodies with 401/403.
        return { kind: 'error', code: e.code ?? (e.status === 429 ? 'rate_limited' : 'invalid_credentials'), message: e.message }
      }
      throw e
    }
  }

  async function login(tenant: string | null, email: string, password: string) {
    auth.setTenant(tenant || null)
    return call('/auth/login', { tenant: tenant || null, email, password })
  }
  const verifyMfa = (challengeToken: string, code: string, isRecoveryCode: boolean) => call('/auth/mfa', { challengeToken, code, isRecoveryCode })
  const externalLogin = (provider: string, idToken: string, tenant: string | null) => call('/auth/external', { provider, idToken, tenant })

  async function switchTenant(choice: TenantChoice) {
    const tokens = await http.post<{ accessToken: string; accessTokenExpiresAt: string }>(`/auth/switch-tenant/${choice.tenantId}`)
    auth.set(tokens)
    auth.setTenant(choice.subdomain)
    await loadMe()
  }

  async function logout() {
    try { await http.post('/auth/logout') } catch { /* already signed out */ }
    auth.set(null)
    auth.company = null
    company.value = null
    me.value = null
  }

  /** Called by the HTTP layer when a refresh fails mid-session. */
  function expire() {
    auth.set(null)
    auth.company = null
    company.value = null
    me.value = null
  }

  return { me, ready, companies, company, setCompany, mustChangePassword, isAuthenticated, platformOnly, menu, flatMenu, can, hasModule, hasFeature, loadMe, bootstrap, login, verifyMfa, externalLogin, switchTenant, logout, expire }
})
