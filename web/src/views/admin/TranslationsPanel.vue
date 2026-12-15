<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import SelectButton from 'primevue/selectbutton'
import Checkbox from 'primevue/checkbox'
import { http } from '@/api/http'
import { i18n, mergeOverrides, type Lang } from '@/i18n'
import { useNotify } from '@/composables/useNotify'

/** Tenant wording overrides: every built-in UI string can be re-worded per language. */
const notify = useNotify()
const lang = ref<Lang>('en')
const overrides = ref<Record<string, string>>({})
const edits = ref<Record<string, string>>({})
const search = ref('')
const onlyChanged = ref(false)
const page = ref(0)
const size = 50

function flatten(obj: Record<string, unknown>, prefix = '', out: Record<string, string> = {}) {
  for (const [k, v] of Object.entries(obj)) {
    const key = prefix ? `${prefix}.${k}` : k
    if (v && typeof v === 'object') flatten(v as Record<string, unknown>, key, out)
    else if (typeof v === 'string') out[key] = v
  }
  return out
}
const builtIn = ref<Record<string, string>>({})
async function load() {
  const [en, current] = await Promise.all([
    import('@/i18n/locales/en').then(m => flatten(m.default as Record<string, unknown>)),
    lang.value === 'ar' ? import('@/i18n/locales/ar').then(m => flatten(m.default as Record<string, unknown>)) : Promise.resolve(null)
  ])
  builtIn.value = Object.fromEntries(Object.keys(en).map(k => [k, current ? current[k] ?? en[k] : en[k]]))
  overrides.value = (await notify.attempt(() => http.get<Record<string, string>>(`/public/translations/${lang.value}`))) ?? {}
  edits.value = { ...overrides.value }
  page.value = 0
}
onMounted(load)
watch(lang, load)
const keys = computed(() => {
  const q = search.value.toLowerCase()
  return Object.keys(builtIn.value).filter(k => (!onlyChanged.value || overrides.value[k]) && (!q || k.toLowerCase().includes(q) || builtIn.value[k].toLowerCase().includes(q) || (edits.value[k] ?? '').toLowerCase().includes(q)))
})
const visible = computed(() => keys.value.slice(page.value * size, (page.value + 1) * size))
const dirty = computed(() => Object.keys({ ...edits.value, ...overrides.value }).some(k => (edits.value[k] || '') !== (overrides.value[k] || '')))
async function save() {
  // Empty values remove the override and restore the built-in text.
  const values: Record<string, string> = {}
  for (const k of new Set([...Object.keys(edits.value), ...Object.keys(overrides.value)])) values[k] = (edits.value[k] ?? '').trim()
  const n = await notify.attempt(() => http.put<number>(`/config/translations/${lang.value}`, { values }), 'common.saved')
  if (n !== undefined) {
    const kept = Object.fromEntries(Object.entries(values).filter(([, v]) => v))
    if (i18n.global.locale.value === lang.value) mergeOverrides(lang.value, { ...builtIn.value, ...kept })
    load()
  }
}
const languages = [{ value: 'en', label: 'English' }, { value: 'ar', label: 'العربية' }]
</script>

<template>
  <div class="hcm-card">
    <div class="mb-3 flex flex-wrap items-center gap-2">
      <SelectButton v-model="lang" :options="languages" option-label="label" option-value="value" :allow-empty="false" />
      <InputText v-model="search" :placeholder="$t('common.search')" class="w-64" @input="page = 0" />
      <label class="flex items-center gap-2 text-sm"><Checkbox v-model="onlyChanged" binary @change="page = 0" />{{ $t('admin.onlyCustomized') }}</label>
      <span class="flex-1" />
      <span class="text-xs text-surface-500">{{ keys.length }}</span>
      <Button :label="$t('common.save')" icon="pi pi-check" :disabled="!dirty" @click="save" />
    </div>
    <table class="w-full text-sm">
      <thead class="text-xs text-surface-500"><tr><th class="w-1/4 p-1 text-start">{{ $t('admin.key') }}</th><th class="w-1/3 p-1 text-start">{{ $t('admin.defaultText') }}</th><th class="p-1 text-start">{{ $t('admin.customText') }}</th></tr></thead>
      <tbody>
        <tr v-for="k in visible" :key="k" class="border-t border-surface-100 dark:border-surface-800">
          <td class="p-1 font-mono text-[11px] text-surface-500" dir="ltr">{{ k }}</td>
          <td class="p-1" :dir="lang === 'ar' ? 'rtl' : 'ltr'">{{ builtIn[k] }}</td>
          <td class="p-1"><InputText v-model="edits[k]" size="small" class="w-full" :dir="lang === 'ar' ? 'rtl' : 'ltr'" :class="overrides[k] ? 'border-primary-400' : ''" /></td>
        </tr>
      </tbody>
    </table>
    <div class="mt-3 flex items-center justify-end gap-2 text-sm">
      <Button icon="pi pi-chevron-left" text rounded :disabled="page === 0" :aria-label="$t('common.previous')" class="rtl:rotate-180" @click="page--" />
      <span>{{ page + 1 }} / {{ Math.max(1, Math.ceil(keys.length / size)) }}</span>
      <Button icon="pi pi-chevron-right" text rounded :disabled="(page + 1) * size >= keys.length" :aria-label="$t('common.next')" class="rtl:rotate-180" @click="page++" />
    </div>
  </div>
</template>
