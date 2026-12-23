import { describe, expect, it } from 'vitest'
import { loginAddress, resolveTenantFromHost } from '@/api/http'

describe('resolveTenantFromHost', () => {
  const bases = ['app.workive.example']

  it('takes the first label under a base domain', () => {
    expect(resolveTenantFromHost('acme.app.workive.example', bases)).toBe('acme')
    expect(resolveTenantFromHost('ACME.App.Workive.Example', bases)).toBe('acme')
  })

  it('ignores the base domain itself and reserved labels', () => {
    expect(resolveTenantFromHost('app.workive.example', bases)).toBeNull()
    expect(resolveTenantFromHost('www.app.workive.example', bases)).toBeNull()
    expect(resolveTenantFromHost('a.b.app.workive.example', bases)).toBeNull()
  })

  it('never treats a hosting provider domain as a tenant', () => {
    expect(resolveTenantFromHost('workive-production.up.railway.app', ['workive-production.up.railway.app'])).toBeNull()
    expect(resolveTenantFromHost('workive-production.up.railway.app', undefined)).toBeNull()
    expect(resolveTenantFromHost('localhost', ['localhost'])).toBeNull()
  })
})

describe('loginAddress', () => {
  const at = (hostname: string, port = '') => loginAddress({ protocol: 'https:', hostname, port }, ['app.workive.example'])
  it('leaves an organization address for the base domain', () => {
    expect(at('acme.app.workive.example')).toBe('https://app.workive.example/login')
    expect(at('acme.app.workive.example', '8443')).toBe('https://app.workive.example:8443/login')
  })
  it('stays on an address that names no organization', () => {
    expect(at('app.workive.example')).toBe('/login')
    expect(at('workive-production.up.railway.app')).toBe('/login')
  })
})
