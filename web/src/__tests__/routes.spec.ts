import { describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'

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
})
