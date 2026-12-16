import { describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useSession } from '@/stores/session'

setActivePinia(createPinia())
const { router } = await import('@/router')

describe('routes', () => {
  it('opens the home page at /, inside the app layout', () => {
    const r = router.resolve('/')
    expect(r.matched).toHaveLength(2)
    expect(r.meta.title).toBe('nav.home')
  })

  it('keeps the sign-in pages at their root URLs', () => {
    for (const [path, title] of [['/login', 'auth.signIn'], ['/signup', 'auth.signUp'], ['/forgot-password', 'auth.forgotPassword'], ['/reset-password', 'auth.resetPassword']]) {
      const r = router.resolve(path)
      expect(r.meta.title).toBe(title)
      expect(r.meta.public).toBe(true)
    }
  })

  it('sends unknown paths to the not-found page', () => {
    expect(router.resolve('/no/such/page').meta.title).toBe('common.notFound')
  })
  it('keeps a platform administrator without an organization on the platform pages', async () => {
    const session = useSession()
    session.ready = true
    session.me = { userId: 'u', email: 'p@x', displayName: 'P', employeeId: null, culture: 'en', timeZone: 'UTC', isTenantAdmin: false, isPlatformAdmin: true,
      tenantId: null, tenantName: null, planCode: null, permissions: [], modules: [], features: [], menu: [], branding: null, unmaskedFields: [] }
    expect(session.platformOnly).toBe(true)
    expect(session.menu.map(m => m.route)).toEqual(['/platform/tenants', '/platform/plans', '/platform/metrics'])
    await router.push('/')
    expect(router.currentRoute.value.path).toBe('/platform/tenants')
    await router.push('/me/profile')
    expect(router.currentRoute.value.path).toBe('/me/profile')
    session.me = null
  })
})
