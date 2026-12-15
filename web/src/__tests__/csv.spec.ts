import { describe, expect, it } from 'vitest'
import { parseCsv } from '@/utils/csv'

describe('parseCsv', () => {
  it('reads a header row and trims values', () => {
    expect(parseCsv('code, name\nA1 , Alpha\nB2,Beta')).toEqual([
      { code: 'A1', name: 'Alpha' },
      { code: 'B2', name: 'Beta' },
    ])
  })

  it('handles quotes, escaped quotes, embedded commas and newlines', () => {
    const rows = parseCsv('name,note\r\n"Haddad, Layla","She said ""hi""\nthen left"\r\n')
    expect(rows).toEqual([{ name: 'Haddad, Layla', note: 'She said "hi"\nthen left' }])
  })

  it('strips the UTF-8 BOM, keeps Arabic text and skips blank lines', () => {
    expect(parseCsv('﻿name\n\nليلى حداد\n\n')).toEqual([{ name: 'ليلى حداد' }])
  })

  it('fills missing trailing cells with empty strings', () => {
    expect(parseCsv('a,b,c\n1')).toEqual([{ a: '1', b: '', c: '' }])
  })

  it('returns nothing for empty input', () => {
    expect(parseCsv('')).toEqual([])
  })
})
