<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import Button from 'primevue/button'
import Select from 'primevue/select'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import ToggleSwitch from 'primevue/toggleswitch'
import Textarea from 'primevue/textarea'
import DatePicker from 'primevue/datepicker'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Tag from 'primevue/tag'
import FieldInput from '@/components/FieldInput.vue'
import { http } from '@/api/http'
import { enumOptions } from '@/resources/options'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, isoDate, loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useI18n } from 'vue-i18n'

export interface SettingDefinition { key: string; category: string; label: Record<string, string>; description: Record<string, string> | null; jsonSchema: string; defaultValueJson: string; lowestScope: string; highestScope: string; isSensitive: boolean }
interface Value { id: string; scope: string; scopeValue: string; valueJson: string; version: number; effectiveFrom: string; effectiveTo: string | null; changeNote: string | null; isSystem: boolean; createdBy: string | null }

/** Edits one configuration setting: a form generated from its default value, saved at a chosen scope with an effective date. */
const props = defineProps<{ definition: SettingDefinition }>()
const { t } = useI18n()
const notify = useNotify()
const SCOPES = ['Tenant', 'Country', 'LegalEntity', 'Branch', 'Department', 'Employee']
const scopes = computed(() => {
  const lo = SCOPES.indexOf(props.definition.lowestScope), hi = SCOPES.indexOf(props.definition.highestScope)
  return enumOptions('SettingScope').filter(o => { const i = SCOPES.indexOf(String(o.value)); return i >= Math.min(lo, hi) && i <= Math.max(lo, hi) })
})
const scope = ref('Tenant')
const scopeValue = ref<string | null>(null)
const effectiveFrom = ref<Date>(new Date())
const note = ref('')
const values = ref<Value[]>([])
const model = ref<Model>({})
const raw = ref('')
const defaults = computed<Model>(() => { try { return JSON.parse(props.definition.defaultValueJson) } catch { return {} } })
const isObject = computed(() => defaults.value !== null && typeof defaults.value === 'object' && !Array.isArray(defaults.value))
const keys = computed(() => (isObject.value ? Object.keys(defaults.value) : []))
const modes: unknown[] = ['Ignore', 'Warn', 'Block']
const kind = (k: string) => { const v = defaults.value[k]; return typeof v === 'boolean' ? 'bool' : typeof v === 'number' ? 'number' : modes.includes(v) ? 'mode' : Array.isArray(v) || (v && typeof v === 'object') ? 'json' : 'text' }
const scopeField = computed<FieldDef | null>(() => ({
  Country: { key: 'v', type: 'select', options: 'countries' }, LegalEntity: { key: 'v', type: 'select', options: 'legalEntities' }, Branch: { key: 'v', type: 'select', options: 'branches' },
  Department: { key: 'v', type: 'select', options: 'departments' }, Employee: { key: 'v', type: 'employee' }
} as Record<string, FieldDef>)[scope.value] ?? null)

async function load() {
  values.value = await http.get<Value[]>(`/config/settings/${props.definition.key}`, { includeHistory: true }).catch(() => [])
  pick()
}
function pick() {
  const current = values.value.find(v => v.scope === scope.value && (v.scopeValue ?? '') === (scopeValue.value ?? '') && !v.effectiveTo)
  let parsed: unknown = defaults.value
  try { if (current) parsed = JSON.parse(current.valueJson) } catch { /* keep defaults */ }
  if (isObject.value) {
    const p = (parsed ?? {}) as Model
    model.value = Object.fromEntries(keys.value.map(k => [k, kind(k) === 'json' ? JSON.stringify(p[k] ?? defaults.value[k]) : (p[k] ?? defaults.value[k])]))
  } else raw.value = JSON.stringify(parsed, null, 2)
}
onMounted(load)
watch(() => props.definition.key, load)
watch([scope, scopeValue], pick)

async function save() {
  let valueJson: string
  try {
    valueJson = isObject.value
      ? JSON.stringify(Object.fromEntries(keys.value.map(k => [k, kind(k) === 'json' ? JSON.parse(model.value[k] || 'null') : model.value[k]])))
      : JSON.stringify(JSON.parse(raw.value))
  } catch { notify.error(new Error('admin.invalidJson')); return }
  const ok = await notify.attempt(() => http.post('/config/settings', { key: props.definition.key, scope: scope.value, scopeValue: scope.value === 'Tenant' ? null : scopeValue.value, valueJson, effectiveFrom: isoDate(effectiveFrom.value), note: note.value || null }), 'common.saved')
  if (ok !== undefined) { note.value = ''; load() }
}
async function remove(v: Value) {
  if (!(await notify.ask('admin.confirmRemoveOverride', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/config/settings/values/${v.id}`), 'common.deleted')) !== undefined) load()
}
const label = (k: string) => { const key = `settings.${props.definition.key}.${k}`; const r = t(key); return r === key || !r ? k.replace(/([A-Z])/g, ' $1').replace(/^./, c => c.toUpperCase()) : r }
</script>

<template>
  <div>
    <div class="mb-1 flex items-start justify-between gap-2">
      <div><h3 class="font-semibold">{{ loc(definition.label) }}</h3><p v-if="definition.description" class="text-sm text-surface-500">{{ loc(definition.description) }}</p></div>
      <Tag :value="definition.key" severity="secondary" class="font-mono !text-[10px]" />
    </div>
    <div class="my-4 flex flex-wrap items-end gap-3 rounded-lg bg-surface-50 p-3 dark:bg-surface-800">
      <div class="w-40"><label class="hcm-label">{{ $t('admin.scope') }}</label><Select v-model="scope" :options="scopes" option-label="label" option-value="value" class="w-full" @update:model-value="scopeValue = null" /></div>
      <div v-if="scopeField" class="w-56"><label class="hcm-label">{{ $t(`enums.SettingScope.${scope}`) }}</label><FieldInput v-model="scopeValue" :field="scopeField" /></div>
      <div class="w-40"><label class="hcm-label">{{ $t('fields.effectiveFrom') }}</label><DatePicker v-model="effectiveFrom" date-format="dd M yy" class="w-full" /></div>
    </div>
    <div v-if="isObject" class="grid gap-x-6 gap-y-3 md:grid-cols-2">
      <div v-for="k in keys" :key="k" :class="kind(k) === 'json' ? 'md:col-span-2' : ''">
        <label v-if="kind(k) === 'bool'" class="flex items-center justify-between gap-3 py-1 text-sm"><span>{{ label(k) }}</span><ToggleSwitch v-model="model[k]" /></label>
        <template v-else>
          <label class="hcm-label">{{ label(k) }}</label>
          <InputNumber v-if="kind(k) === 'number'" v-model="model[k]" :max-fraction-digits="4" class="w-full" input-class="w-full" />
          <Select v-else-if="kind(k) === 'mode'" v-model="model[k]" :options="enumOptions('RuleMode')" option-label="label" option-value="value" class="w-full" />
          <Textarea v-else-if="kind(k) === 'json'" v-model="model[k]" rows="2" class="w-full font-mono text-xs" dir="ltr" />
          <InputText v-else v-model="model[k]" class="w-full" />
        </template>
      </div>
    </div>
    <Textarea v-else v-model="raw" rows="8" class="w-full font-mono text-xs" dir="ltr" />
    <div class="mt-4 flex flex-wrap items-center gap-2">
      <InputText v-model="note" :placeholder="$t('admin.changeNote')" class="min-w-60 flex-1" />
      <Button :label="$t('common.save')" icon="pi pi-check" :disabled="scope !== 'Tenant' && !scopeValue" @click="save" />
    </div>
    <details v-if="values.length" class="mt-4">
      <summary class="cursor-pointer text-sm text-surface-500">{{ $t('admin.overridesHistory', { count: values.length }) }}</summary>
      <DataTable :value="values" size="small" class="mt-2">
        <Column :header="$t('admin.scope')"><template #body="{ data }">{{ $t(`enums.SettingScope.${data.scope}`) }} <span class="text-xs text-surface-500">{{ data.scopeValue }}</span></template></Column>
        <Column field="version" header="v" />
        <Column :header="$t('fields.effectiveFrom')"><template #body="{ data }">{{ fmtDate(data.effectiveFrom) }}<template v-if="data.effectiveTo"> – {{ fmtDate(data.effectiveTo) }}</template></template></Column>
        <Column field="changeNote" :header="$t('fields.notes')" />
        <Column field="createdBy" :header="$t('admin.by')" />
        <Column body-class="text-end"><template #body="{ data }"><Button v-if="!data.isSystem && !data.effectiveTo" icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="remove(data)" /></template></Column>
      </DataTable>
    </details>
  </div>
</template>
