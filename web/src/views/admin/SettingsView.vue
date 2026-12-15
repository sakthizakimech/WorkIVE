<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import SettingEditor, { type SettingDefinition } from '@/components/SettingEditor.vue'
import { http } from '@/api/http'
import { loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

const route = useRoute()
const router = useRouter()
const notify = useNotify()
const session = useSession()
const defs = ref<SettingDefinition[]>([])
onMounted(async () => { defs.value = (await notify.attempt(() => http.get<SettingDefinition[]>('/config/settings/definitions'))) ?? [] })
const groups = computed(() => {
  const m = new Map<string, SettingDefinition[]>()
  for (const d of defs.value) m.set(d.category, [...(m.get(d.category) ?? []), d])
  return [...m.entries()].sort(([a], [b]) => a.localeCompare(b))
})
const selectedKey = computed({ get: () => (route.query.key as string) ?? defs.value[0]?.key, set: k => router.replace({ query: { key: k } }) })
const selected = computed(() => defs.value.find(d => d.key === selectedKey.value) ?? null)
const exportPackage = () => notify.attempt(() => http.download('/config/package', { fileName: 'configuration-package.json' }))
async function importPackage(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  ;(e.target as HTMLInputElement).value = ''
  if (!file) return
  let pkg: unknown
  try { pkg = JSON.parse(await file.text()) } catch { notify.error(new Error('admin.invalidJson')); return }
  const overwrite = await notify.ask('admin.importOverwrite')
  const r = await notify.attempt(() => http.post<Record<string, number>>('/config/package', { package: pkg, overwrite }))
  if (r) notify.success('admin.packageImported', Object.entries(r).map(([k, v]) => `${k}: ${v}`).join(', '))
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.settings')" :subtitle="$t('admin.settingsSubtitle')">
      <template v-if="session.can(P.Settings.Import)">
        <Button :label="$t('admin.exportPackage')" icon="pi pi-download" outlined @click="exportPackage" />
        <label class="p-button p-component p-button-outlined cursor-pointer"><i class="pi pi-upload me-2" />{{ $t('admin.importPackage') }}<input type="file" accept=".json" class="hidden" @change="importPackage" /></label>
      </template>
    </PageHeader>
    <div class="grid gap-4 lg:grid-cols-4">
      <nav class="hcm-card h-fit !p-2">
        <template v-for="[cat, list] in groups" :key="cat">
          <p class="px-3 pb-1 pt-3 text-xs font-semibold uppercase text-surface-500">{{ cat }}</p>
          <button v-for="d in list" :key="d.key" type="button" class="block w-full rounded-lg px-3 py-2 text-start text-sm" :class="d.key === selectedKey ? 'bg-primary-50 font-medium text-primary-700 dark:bg-primary-900/30 dark:text-primary-200' : 'hover:bg-surface-50 dark:hover:bg-surface-800'" @click="selectedKey = d.key">{{ loc(d.label) }}</button>
        </template>
      </nav>
      <div class="hcm-card lg:col-span-3">
        <SettingEditor v-if="selected" :key="selected.key" :definition="selected" />
        <Message v-else severity="secondary" :closable="false">{{ $t('common.nothingHere') }}</Message>
      </div>
    </div>
  </div>
</template>
