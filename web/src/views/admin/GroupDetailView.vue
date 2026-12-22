<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Checkbox from 'primevue/checkbox'
import InputText from 'primevue/inputtext'
import Select from 'primevue/select'
import MultiSelect from 'primevue/multiselect'
import Message from 'primevue/message'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import EmployeePicker from '@/components/EmployeePicker.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { enumOptions, invalidateOptions, resolveOptions, type Option } from '@/resources/options'
import { loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useI18n } from 'vue-i18n'

interface Perm { code: string; module: string; entity: string; action: string }
interface Entry { module: string; entity: string; actions: Perm[] }
const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const notify = useNotify()
const isNew = route.params.id === 'new'
const id = ref(isNew ? null : String(route.params.id))
const tab = ref('permissions')
const model = ref<Model>({ code: '', name: { en: '' }, description: '', defaultScope: 'Own' })
const isSystem = ref(false)
const perms = ref(new Set<string>())
const unmasked = ref<string[]>([])
const members = ref<Model[]>([])
const catalog = ref<Entry[]>([])
const filter = ref('')
const MASKS = ['salary', 'bank', 'nationalId', 'dateOfBirth', 'personalContact']
const fields: FieldDef[] = [{ key: 'code', required: true, disabledWhen: () => !isNew }, { key: 'name', type: 'localized', required: true }, { key: 'description', span: 2 }, { key: 'defaultScope', type: 'select', options: 'enum:DataScope', required: true, hint: 'admin.scopeHint' }]
async function load() {
  catalog.value = (await http.get<Entry[]>('/security/permissions').catch(() => []))
  if (!id.value) return
  const g = await notify.attempt(() => http.get<Model>(`/security/groups/${id.value}`))
  if (!g) return
  model.value = { code: g.code, name: g.name, description: g.description ?? '', defaultScope: g.defaultScope }
  isSystem.value = g.isSystem; perms.value = new Set(g.permissions); unmasked.value = g.unmaskedFields; members.value = g.members
}
onMounted(load)
const modules = computed(() => {
  const m = new Map<string, Entry[]>()
  for (const e of catalog.value) {
    if (filter.value && !`${e.module} ${e.entity}`.toLowerCase().includes(filter.value.toLowerCase())) continue
    m.set(e.module, [...(m.get(e.module) ?? []), e])
  }
  return [...m.entries()]
})
const toggle = (code: string, on: boolean) => (on ? perms.value.add(code) : perms.value.delete(code))
const entityAll = (e: Entry) => e.actions.every(a => perms.value.has(a.code))
const setEntity = (e: Entry, on: boolean) => e.actions.forEach(a => toggle(a.code, on))
const setModule = (list: Entry[], on: boolean) => list.forEach(e => setEntity(e, on))
async function save() {
  const newId = await notify.attempt(() => http.post<string>('/security/groups', { id: id.value, ...model.value, permissions: [...perms.value], unmaskedFields: unmasked.value }), 'common.saved')
  if (!newId) return
  invalidateOptions('userGroups', 'userGroupCodes')
  if (isNew) router.replace(`/admin/groups/${newId}`).then(() => { id.value = newId; load() })
}
async function remove() {
  if (!(await notify.ask('common.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/security/groups/${id.value}`), 'common.deleted')) !== undefined) { invalidateOptions('userGroups', 'userGroupCodes'); router.replace('/admin/groups') }
}
// Members (picked via the user search)
const newMember = ref<string | null>(null)
const newScope = ref<string | null>(null)
const newScopeValues = ref<string[]>([])
/** Where each scope's values come from; scopes not listed take no values. */
const SCOPE_SOURCES: Record<string, string> = { Department: 'departments', LegalEntity: 'legalEntities', Country: 'countries', Region: 'regions', Dimension: 'dimensionValues' }
const valueOptions = ref<Option[]>([])
const labels = ref(new Map<string, string>())
watch(newScope, async s => { newScopeValues.value = []; valueOptions.value = s && SCOPE_SOURCES[s] ? await resolveOptions(SCOPE_SOURCES[s]).catch(() => []) : [] })
async function addMember() {
  const ok = await notify.attempt(() => http.post(`/security/groups/${id.value}/members`, { add: [{ userId: newMember.value, scope: newScope.value, scopeValue: newScopeValues.value.join(',') || null }], remove: [] }), 'common.saved')
  if (ok !== undefined) { newMember.value = null; newScope.value = null; newScopeValues.value = []; load() }
}
// Member scope values are ids (or country codes): show their names.
onMounted(async () => {
  const lists = await Promise.all(Object.values(SCOPE_SOURCES).map(s => resolveOptions(s).catch(() => [] as Option[])))
  labels.value = new Map(lists.flat().map(o => [String(o.value), o.label]))
})
const scopeLabel = (value: string) => value.split(',').map(v => labels.value.get(v) ?? v).join(', ')
async function removeMember(m: Model) {
  if ((await notify.attempt(() => http.post(`/security/groups/${id.value}/members`, { add: [], remove: [m.userId] }), 'common.saved')) !== undefined) load()
}
const scopeOptions = enumOptions('DataScope')
</script>

<template>
  <div>
    <PageHeader :title="isNew ? $t('admin.newGroup') : loc(model.name)" :subtitle="model.code" back="/admin/groups">
      <Button v-if="!isNew && !isSystem" icon="pi pi-trash" severity="danger" text :aria-label="$t('common.delete')" @click="remove" />
      <Button :label="$t('common.save')" icon="pi pi-check" :disabled="!model.code || !model.name?.en" @click="save" />
    </PageHeader>
    <Message v-if="isSystem" severity="info" :closable="false" class="mb-4">{{ $t('admin.systemGroupHint') }}</Message>
    <div class="hcm-card mb-4"><DynamicForm :fields="fields" :model="model" :is-edit="!isNew" /></div>
    <Tabs v-model:value="tab">
      <TabList><Tab value="permissions">{{ $t('admin.permissions') }} ({{ perms.size }})</Tab><Tab value="masking">{{ $t('admin.dataVisibility') }}</Tab><Tab v-if="!isNew" value="members">{{ $t('admin.members') }} ({{ members.length }})</Tab></TabList>
      <TabPanels class="!px-0">
        <TabPanel value="permissions">
          <InputText v-model="filter" :placeholder="$t('common.search')" class="mb-3 w-72" />
          <div class="space-y-4">
            <div v-for="[mod, list] in modules" :key="mod" class="hcm-card">
              <div class="mb-2 flex items-center justify-between"><h3 class="font-semibold">{{ mod }}</h3>
                <span class="flex gap-1"><Button :label="$t('common.selectAll')" text size="small" @click="setModule(list, true)" /><Button :label="$t('common.clear')" text size="small" severity="secondary" @click="setModule(list, false)" /></span></div>
              <table class="w-full text-sm">
                <tr v-for="e in list" :key="e.entity" class="border-t border-surface-100 dark:border-surface-800">
                  <td class="w-48 py-2"><label class="flex items-center gap-2 font-medium"><Checkbox :model-value="entityAll(e)" binary @update:model-value="v => setEntity(e, v)" />{{ e.entity }}</label></td>
                  <td class="py-2"><span class="flex flex-wrap gap-x-4 gap-y-1"><label v-for="a in e.actions" :key="a.code" class="flex items-center gap-1.5" :title="a.code"><Checkbox :model-value="perms.has(a.code)" binary @update:model-value="v => toggle(a.code, v)" />{{ a.action }}</label></span></td>
                </tr>
              </table>
            </div>
          </div>
        </TabPanel>
        <TabPanel value="masking">
          <div class="hcm-card max-w-xl">
            <p class="mb-3 text-sm text-surface-500">{{ $t('admin.unmaskHint') }}</p>
            <label v-for="m in MASKS" :key="m" class="flex items-center gap-2 py-1.5"><Checkbox v-model="unmasked" :value="m" />{{ $t(`admin.mask.${m}`) }}</label>
          </div>
        </TabPanel>
        <TabPanel value="members">
          <div class="hcm-card mb-4 flex flex-wrap items-end gap-2">
            <div class="w-72"><label class="hcm-label">{{ $t('fields.user') }}</label><EmployeePicker v-model="newMember" mode="user" /></div>
            <div class="w-44"><label class="hcm-label">{{ $t('admin.scopeOverride') }}</label><Select v-model="newScope" :options="scopeOptions" option-label="label" option-value="value" show-clear class="w-full" :placeholder="t('admin.groupDefault')" /></div>
            <div v-if="newScope && SCOPE_SOURCES[newScope]" class="w-72"><label class="hcm-label">{{ $t('admin.scopeValue') }}</label><MultiSelect v-model="newScopeValues" :options="valueOptions" option-label="label" option-value="value" filter display="chip" class="w-full" :placeholder="$t('admin.scopeOwnUnit')" /></div>
            <Button :label="$t('common.add')" icon="pi pi-plus" :disabled="!newMember" @click="addMember" />
            <p class="w-full text-xs text-surface-500">{{ $t('admin.scopeHelp') }}</p>
          </div>
          <div class="hcm-card">
            <DataTable :value="members" size="small">
              <template #empty>{{ $t('common.nothingHere') }}</template>
              <Column field="displayName" :header="$t('fields.user')" />
              <Column field="email" :header="$t('fields.email')" />
              <Column :header="$t('admin.scope')"><template #body="{ data }">{{ $t(`enums.DataScope.${data.scope}`) }}<span v-if="data.scopeValue" class="text-xs text-surface-500"> ({{ scopeLabel(data.scopeValue) }})</span></template></Column>
              <Column body-class="text-end"><template #body="{ data }"><Button icon="pi pi-times" text rounded severity="danger" :aria-label="$t('common.remove')" @click="removeMember(data)" /></template></Column>
            </DataTable>
          </div>
        </TabPanel>
      </TabPanels>
    </Tabs>
  </div>
</template>
