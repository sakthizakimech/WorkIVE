import { afterEach, describe, expect, it, vi } from 'vitest'
import { http } from '@/api/http'

afterEach(() => vi.unstubAllGlobals())

describe('http', () => {
  it('resolves a 204 to null, so actions without a body still count as successful', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 204 })))
    const r = await http.post('/payroll/runs/x/submit', {})
    expect(r).toBeNull()
    expect(r).not.toBeUndefined()
  })
})
