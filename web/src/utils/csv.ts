import { fmtDate, fmtDateTime, loc } from './format'

/** Client-side CSV export of the rows currently shown in a table (UTF-8 BOM so Excel keeps Arabic text). */
export function exportCsv(fileName: string, columns: { key: string; label: string; type?: string }[], rows: Record<string, unknown>[]) {
  const esc = (v: unknown) => {
    const s = v === null || v === undefined ? '' : String(v)
    return /[",\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s
  }
  const value = (row: Record<string, unknown>, c: { key: string; type?: string }) => {
    const v = c.key.split('.').reduce<unknown>((o, k) => (o == null ? o : (o as Record<string, unknown>)[k]), row)
    if (c.type === 'date') return fmtDate(v as string)
    if (c.type === 'datetime') return fmtDateTime(v as string)
    if (c.type === 'localized') return loc(v as Record<string, string>)
    if (Array.isArray(v)) return v.join('; ')
    if (v && typeof v === 'object') return JSON.stringify(v)
    return v
  }
  const lines = [columns.map(c => esc(c.label)).join(','), ...rows.map(r => columns.map(c => esc(value(r, c))).join(','))]
  const blob = new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const a = Object.assign(document.createElement('a'), { href: url, download: fileName })
  a.click()
  setTimeout(() => URL.revokeObjectURL(url), 5000)
}

/** Minimal RFC 4180 parser used by the import screens. */
export function parseCsv(text: string): Record<string, string>[] {
  const rows: string[][] = []
  let field = '', row: string[] = [], quoted = false
  const src = text.replace(/^﻿/, '')
  for (let i = 0; i < src.length; i++) {
    const c = src[i]
    if (quoted) {
      if (c === '"' && src[i + 1] === '"') { field += '"'; i++ }
      else if (c === '"') quoted = false
      else field += c
    } else if (c === '"') quoted = true
    else if (c === ',') { row.push(field); field = '' }
    else if (c === '\n' || c === '\r') {
      if (c === '\r' && src[i + 1] === '\n') i++
      row.push(field); field = ''
      if (row.some(x => x.trim())) rows.push(row)
      row = []
    } else field += c
  }
  row.push(field)
  if (row.some(x => x.trim())) rows.push(row)
  const [header, ...data] = rows
  if (!header) return []
  const keys = header.map(h => h.trim())
  return data.map(r => Object.fromEntries(keys.map((k, i) => [k, (r[i] ?? '').trim()])))
}
