import { createI18n } from 'vue-i18n'
import en from './locales/en'
import ar from './locales/ar'

export type Lang = 'en' | 'ar'
export const LANGUAGES: { code: Lang; label: string; dir: 'ltr' | 'rtl' }[] = [
  { code: 'en', label: 'English', dir: 'ltr' },
  { code: 'ar', label: 'العربية', dir: 'rtl' }
]
const STORAGE_KEY = 'hcm.lang'

function initial(): Lang {
  const saved = localStorage.getItem(STORAGE_KEY)
  if (saved === 'en' || saved === 'ar') return saved
  return navigator.language?.startsWith('ar') ? 'ar' : 'en'
}

/** "employeeName" / "fields.employeeName" → "Employee name": a readable fallback for keys with no translation. */
export function humanize(key: string): string {
  const last = key.split('.').pop() ?? key
  const words = last.replace(/([a-z0-9])([A-Z])/g, '$1 $2').replace(/[_-]+/g, ' ').trim().toLowerCase()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

export const i18n = createI18n({
  legacy: false,
  locale: initial(),
  fallbackLocale: 'en',
  messages: { en, ar },
  missingWarn: false,
  fallbackWarn: false,
  missing: (_locale, key) => humanize(key)
})

export function applyDirection(lang: Lang) {
  const meta = LANGUAGES.find(l => l.code === lang)!
  document.documentElement.lang = lang
  document.documentElement.dir = meta.dir
}

export function setLanguage(lang: Lang) {
  i18n.global.locale.value = lang
  localStorage.setItem(STORAGE_KEY, lang)
  applyDirection(lang)
}

/** Tenant-specific wording overrides (Admin → Templates → Translations) layered over the built-in messages. */
export function mergeOverrides(lang: Lang, overrides: Record<string, string>) {
  const nested: Record<string, unknown> = {}
  for (const [path, value] of Object.entries(overrides)) {
    const parts = path.split('.')
    let node = nested as Record<string, unknown>
    parts.slice(0, -1).forEach(p => (node = (node[p] ??= {}) as Record<string, unknown>))
    node[parts[parts.length - 1]] = value
  }
  i18n.global.mergeLocaleMessage(lang, nested)
}

applyDirection(i18n.global.locale.value as Lang)
