<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import Checkbox from 'primevue/checkbox'
import Tag from 'primevue/tag'
import Dialog from 'primevue/dialog'
import PageHeader from '@/components/PageHeader.vue'
import LocalizedInput from '@/components/LocalizedInput.vue'
import { http } from '@/api/http'
import type { LocalizedText } from '@/api/types'
import { invalidateOptions } from '@/resources/options'
import { loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Val { id?: string; code: string; label: LocalizedText; order: number; parentCode: string | null; metadataJson: string | null; isActive: boolean }
interface LType { id: string; code: string; name: LocalizedText; isSystem: boolean; isOverridden: boolean; values: Val[] }
const notify = useNotify()
const types = ref<LType[]>([])
const selectedCode = ref<string | null>(null)
const name = ref<LocalizedText>({ en: '' })
const values = ref<Val[]>([])
const dirty = ref(false)
const search = ref('')
const selected = computed(() => types.value.find(t => t.code === selectedCode.value) ?? null)
const filtered = computed(() => types.value.filter(t => !search.value || `${t.code} ${loc(t.name)}`.toLowerCase().includes(search.value.toLowerCase())))
async function load() {
  types.value = (await notify.attempt(() => http.get<LType[]>('/config/lookups'))) ?? []
  if (!selectedCode.value && types.value.length) pick(types.value[0])
  else if (selected.value) pick(selected.value)
}
function pick(t: LType) { selectedCode.value = t.code; name.value = { ...t.name }; values.value = t.values.map(v => ({ ...v, label: { ...v.label } })).sort((a, b) => a.order - b.order); dirty.value = false }
onMounted(load)
const add = () => { values.value.push({ code: '', label: { en: '' }, order: (values.value.at(-1)?.order ?? 0) + 10, parentCode: null, metadataJson: null, isActive: true }); dirty.value = true }
async function save() {
  if (values.value.some(v => !v.code || !v.label.en)) { notify.error(new Error('admin.lookupIncomplete')); return }
  const ok = await notify.attempt(() => http.put(`/config/lookups/${selectedCode.value}`, { code: selectedCode.value, name: name.value, values: values.value.map(v => ({ id: v.id ?? '00000000-0000-0000-0000-000000000000', ...v })) }), 'common.saved')
  if (ok !== undefined) { invalidateOptions(`lookup:${selectedCode.value}`, 'lookupTypes'); load() }
}
const newDialog = ref(false)
const newCode = ref('')
const newName = ref<LocalizedText>({ en: '' })
async function createType() {
  const code = newCode.value.trim().toUpperCase().replace(/[^A-Z0-9_]+/g, '_')
  const ok = await notify.attempt(() => http.put(`/config/lookups/${code}`, { code, name: newName.value, values: [] }), 'common.saved')
  if (ok !== undefined) { newDialog.value = false; selectedCode.value = code; invalidateOptions('lookupTypes'); load() }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.lookups')" :subtitle="$t('admin.lookupsSubtitle')"><Button :label="$t('admin.newLookup')" icon="pi pi-plus" outlined @click="newCode = ''; newName = { en: '' }; newDialog = true" /></PageHeader>
    <div class="grid gap-4 lg:grid-cols-4">
      <div class="hcm-card h-fit !p-2">
        <InputText v-model="search" :placeholder="$t('common.search')" class="mb-2 w-full" />
        <button v-for="t in filtered" :key="t.code" type="button" class="flex w-full items-center justify-between rounded-lg px-3 py-2 text-start text-sm" :class="t.code === selectedCode ? 'bg-primary-50 font-medium text-primary-700 dark:bg-primary-900/30 dark:text-primary-200' : 'hover:bg-surface-50 dark:hover:bg-surface-800'" @click="pick(t)">
          <span>{{ loc(t.name) }}<span class="block font-mono text-[10px] text-surface-400">{{ t.code }}</span></span><span class="text-xs text-surface-500">{{ t.values.length }}</span>
        </button>
      </div>
      <div v-if="selected" class="hcm-card lg:col-span-3">
        <div class="mb-3 flex flex-wrap items-center gap-2">
          <div class="min-w-64 flex-1"><LocalizedInput v-model="name" @update:model-value="dirty = true" /></div>
          <Tag v-if="selected.isSystem" :value="$t('dashboard.system')" severity="secondary" /><Tag v-if="selected.isOverridden" :value="$t('admin.customized')" severity="info" />
          <Button :label="$t('admin.addValue')" icon="pi pi-plus" outlined @click="add" />
          <Button :label="$t('common.save')" icon="pi pi-check" :disabled="!dirty" @click="save" />
        </div>
        <table class="w-full text-sm">
          <thead class="text-xs text-surface-500"><tr><th class="w-36 p-1 text-start">{{ $t('fields.code') }}</th><th class="p-1 text-start">{{ $t('fields.label') }}</th><th class="w-24 p-1">{{ $t('fields.order') }}</th><th class="w-32 p-1">{{ $t('admin.parent') }}</th><th class="w-16 p-1">{{ $t('common.active') }}</th></tr></thead>
          <tbody>
            <tr v-for="(v, i) in values" :key="i" class="border-t border-surface-100 align-top dark:border-surface-800">
              <td class="p-1"><InputText v-model="v.code" size="small" class="w-full font-mono" :disabled="!!v.id" @input="dirty = true" /></td>
              <td class="p-1"><LocalizedInput v-model="v.label" @update:model-value="dirty = true" /></td>
              <td class="p-1"><InputNumber v-model="v.order" size="small" input-class="w-20" @input="dirty = true" /></td>
              <td class="p-1"><InputText v-model="v.parentCode" size="small" class="w-full" @input="dirty = true" /></td>
              <td class="p-1 text-center"><Checkbox v-model="v.isActive" binary @change="dirty = true" /></td>
            </tr>
          </tbody>
        </table>
        <p class="mt-3 text-xs text-surface-500">{{ $t('admin.lookupHint') }}</p>
      </div>
    </div>
    <Dialog v-model:visible="newDialog" modal :header="$t('admin.newLookup')" :style="{ width: '30rem' }">
      <div class="space-y-3"><div><label class="hcm-label">{{ $t('fields.code') }}</label><InputText v-model="newCode" class="w-full font-mono" placeholder="SKILL_LEVEL" /></div><div><label class="hcm-label">{{ $t('fields.name') }}</label><LocalizedInput v-model="newName" /></div></div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="newDialog = false" /><Button :label="$t('common.create')" :disabled="!newCode || !newName.en" @click="createType" /></template>
    </Dialog>
  </div>
</template>
