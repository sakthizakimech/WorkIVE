import { beforeEach, describe, expect, it } from 'vitest'
import { i18n } from '@/i18n'
import { fmtMinutes, initials, isoDate, loc, parseDate, statusSeverity } from '@/utils/format'

describe('format helpers', () => {
  beforeEach(() => { i18n.global.locale.value = 'en' })

  it('picks the current language from localized text, falling back to English', () => {
    const text = { en: 'Leave', ar: 'إجازة' }
    expect(loc(text)).toBe('Leave')
    i18n.global.locale.value = 'ar'
    expect(loc(text)).toBe('إجازة')
    expect(loc({ en: 'Only English' })).toBe('Only English')
    expect(loc(null)).toBe('')
  })

  it('formats minutes as hours and minutes', () => {
    expect(fmtMinutes(0)).toBe('0h')
    expect(fmtMinutes(480)).toBe('8h')
    expect(fmtMinutes(135)).toBe('2h 15m')
  })

  it('round-trips API dates without a time-zone shift', () => {
    expect(isoDate(parseDate('2026-02-28'))).toBe('2026-02-28')
    expect(isoDate(null)).toBeNull()
  })

  it('builds initials from the first two names', () => {
    expect(initials('Layla Haddad')).toBe('LH')
    expect(initials('Omar Al Mansoori')).toBe('OA')
    expect(initials(undefined)).toBe('')
  })

  it('maps statuses to severities', () => {
    expect(statusSeverity('Approved')).toBe('success')
    expect(statusSeverity('Pending')).toBe('warn')
    expect(statusSeverity('Rejected')).toBe('danger')
    expect(statusSeverity('Something else')).toBe('secondary')
  })
})
