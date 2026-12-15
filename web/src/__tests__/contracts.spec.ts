import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import { P } from '@/utils/permissions'
import en from '@/i18n/locales/en'
import ar from '@/i18n/locales/ar'

const flatten = (o: Record<string, unknown>, prefix = ''): string[] =>
  Object.entries(o).flatMap(([k, v]) => (v && typeof v === 'object' ? flatten(v as Record<string, unknown>, `${prefix}${k}.`) : [`${prefix}${k}`]))

describe('frontend contracts', () => {
  it('permission codes match the API catalog (HCM.Domain/Security/Permissions.cs)', () => {
    const source = readFileSync(resolve(process.cwd(), '../src/HCM.Domain/Security/Permissions.cs'), 'utf8')
    const api = [...source.matchAll(/public const string \w+ = "([^"]+)"/g)].map(m => m[1]).sort()
    const web = Object.values(P).flatMap(group => Object.values(group)).sort()
    expect(web).toEqual(api)
  })

  it('English and Arabic locales define the same keys', () => {
    const enKeys = flatten(en).sort()
    const arKeys = flatten(ar).sort()
    expect(arKeys.filter(k => !enKeys.includes(k))).toEqual([])
    expect(enKeys.filter(k => !arKeys.includes(k))).toEqual([])
  })

  it('no Arabic string is left untranslated in Latin script', () => {
    const value = (k: string) => k.split('.').reduce<unknown>((o, p) => (o as Record<string, unknown>)[p], ar)
    const latinOnly = flatten(ar).filter(k => { const v = value(k); return typeof v === 'string' && /[A-Za-z]{4,}/.test(v.replace(/\{\w+\}/g, '')) && !/[\u0600-\u06FF]/.test(v) })
    // Product and file-format names stay in Latin script in Arabic UIs.
    const allowed = ['enums.BankFileFormat.Neft', 'enums.ExportFormat.Excel', 'enums.Status.Excel', 'enums.Status.Neft']
    expect(latinOnly.filter(k => !allowed.includes(k))).toEqual([])
  })
})
