import type { LocalizedText } from '@/api/types'
import { i18n } from '@/i18n'

const locale = () => (i18n.global.locale.value === 'ar' ? 'ar-AE' : 'en-GB')

/** Picks the current language from a localized text, falling back to English then any value. */
export function loc(text: LocalizedText | string | null | undefined): string {
  if (!text) return ''
  if (typeof text === 'string') return text
  return text[i18n.global.locale.value] || text.en || Object.values(text)[0] || ''
}

export function fmtDate(value: string | Date | null | undefined, opts: Intl.DateTimeFormatOptions = { day: '2-digit', month: 'short', year: 'numeric' }): string {
  if (!value) return ''
  const d = typeof value === 'string' ? (value.length === 10 ? new Date(value + 'T00:00:00') : new Date(value)) : value
  return isNaN(d.getTime()) ? String(value) : new Intl.DateTimeFormat(locale(), opts).format(d)
}
export const fmtDateTime = (v: string | Date | null | undefined) => fmtDate(v, { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })
export const fmtTime = (v: string | Date | null | undefined) => fmtDate(v, { hour: '2-digit', minute: '2-digit' })

export function fmtMoney(amount: number | null | undefined, currency?: string | null): string {
  if (amount === null || amount === undefined) return ''
  try {
    return new Intl.NumberFormat(locale(), currency ? { style: 'currency', currency, maximumFractionDigits: 2 } : { maximumFractionDigits: 2 }).format(Number(amount))
  } catch {
    return `${Number(amount).toFixed(2)} ${currency ?? ''}`.trim()
  }
}
export const fmtNumber = (n: number | null | undefined, digits = 2) => (n === null || n === undefined ? '' : new Intl.NumberFormat(locale(), { maximumFractionDigits: digits }).format(Number(n)))

export function fmtMinutes(min: number | null | undefined): string {
  if (!min) return '0h'
  const h = Math.floor(min / 60), m = min % 60
  return m ? `${h}h ${m}m` : `${h}h`
}

export function monthName(month: number, year?: number): string {
  return new Intl.DateTimeFormat(locale(), { month: 'long', ...(year ? { year: 'numeric' } : {}) }).format(new Date(year ?? 2000, month - 1, 1))
}

/** yyyy-MM-dd in local time (DateOnly on the API). */
export function isoDate(d: Date | null | undefined): string | null {
  if (!d) return null
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`
}
export const parseDate = (s: string | null | undefined): Date | null => (s ? new Date(s.length === 10 ? s + 'T00:00:00' : s) : null)

export function initials(name: string | null | undefined): string {
  return (name ?? '').split(/\s+/).filter(Boolean).slice(0, 2).map(p => p[0]).join('').toUpperCase()
}

export const statusSeverity = (status: string | null | undefined): 'success' | 'info' | 'warn' | 'danger' | 'secondary' | 'contrast' => {
  switch (status) {
    case 'Approved': case 'Verified': case 'Active': case 'Present': case 'Completed': case 'Paid': case 'Published': case 'Available': case 'Locked': return 'success'
    case 'Submitted': case 'InProgress': case 'Calculated': case 'InReview': case 'Trialing': case 'Trial': case 'Assigned': case 'Queued': case 'Running': case 'Probation': case 'Open': return 'info'
    case 'Late': case 'HalfDay': case 'Returned': case 'Pending': case 'PastDue': case 'OnNotice': case 'InMaintenance': case 'Draft': case 'Onboarding': return 'warn'
    case 'Rejected': case 'Absent': case 'Cancelled': case 'Failed': case 'Terminated': case 'Suspended': case 'Lost': case 'Disposed': case 'Void': return 'danger'
    default: return 'secondary'
  }
}
