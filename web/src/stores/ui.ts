import { defineStore } from 'pinia'
import { ref, watch } from 'vue'
import { updatePrimaryPalette } from '@primeuix/themes'
import { palette } from '@primeuix/styled'
import type { Branding } from '@/api/types'
import { i18n, setLanguage, type Lang } from '@/i18n'

export const useUi = defineStore('ui', () => {
  const dark = ref(localStorage.getItem('hcm.theme') === 'dark' || (!localStorage.getItem('hcm.theme') && matchMedia('(prefers-color-scheme: dark)').matches))
  const sidebarCollapsed = ref(localStorage.getItem('hcm.sidebar') === 'collapsed')
  const mobileNavOpen = ref(false)
  const lang = ref<Lang>(i18n.global.locale.value as Lang)
  const branding = ref<Branding | null>(null)

  watch(dark, v => {
    document.documentElement.classList.toggle('app-dark', v)
    localStorage.setItem('hcm.theme', v ? 'dark' : 'light')
  }, { immediate: true })
  watch(sidebarCollapsed, v => localStorage.setItem('hcm.sidebar', v ? 'collapsed' : 'expanded'))

  function setLang(l: Lang) { lang.value = l; setLanguage(l) }

  /** Applies tenant branding: primary palette, sidebar colour and theme preference. */
  function applyBranding(b: Branding | null) {
    branding.value = b
    if (!b) return
    if (/^#[0-9a-f]{6}$/i.test(b.primaryColor)) updatePrimaryPalette(palette(b.primaryColor) as unknown as Parameters<typeof updatePrimaryPalette>[0])
    const root = document.documentElement.style
    root.setProperty('--hcm-sidebar', b.sidebarColor || '#0f172a')
    root.setProperty('--hcm-accent', b.accentColor || b.primaryColor)
    if (b.theme === 'dark' && !localStorage.getItem('hcm.theme')) dark.value = true
    document.querySelector('meta[name=theme-color]')?.setAttribute('content', b.primaryColor)
  }

  return { dark, sidebarCollapsed, mobileNavOpen, lang, branding, setLang, applyBranding }
})
