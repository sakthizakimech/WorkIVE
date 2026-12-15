<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import Button from 'primevue/button'
import Select from 'primevue/select'
import Textarea from 'primevue/textarea'
import Tag from 'primevue/tag'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import ResourcePage from '@/components/ResourcePage.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import { resources } from '@/resources/registry'
import { resolveOptions, type Option } from '@/resources/options'
import type { FieldDef, Model, ResourceConfig } from '@/resources/types'
import { customFieldDefs, type CustomFieldDef } from '@/resources/employeeForms'
import { P } from '@/utils/permissions'
import { useSession } from '@/stores/session'
import { useNotify } from '@/composables/useNotify'

interface Layout { id: string; entityType: string; countryCode: string | null; role: string | null; schemaJson: string; version: number; isSystem: boolean }
const session = useSession()
const notify = useNotify()
const tab = ref(session.can(P.Organization.CustomFieldsManage) ? 'fields' : 'layouts')

// Custom fields: the shared resource definition, switchable between entity types.
const entityType = ref('Employee')
const fieldsConfig = computed<ResourceConfig>(() => ({ ...resources.customFields, list: { path: `/organization/custom-fields/${entityType.value}` } }))

// Form layouts: JSON describing section order, hidden and read-only fields per country / role.
const layouts = ref<Layout[]>([])
const countries = ref<Option[]>([])
const roles = ref<Option[]>([])
const scopeCountry = ref<string | null>(null)
const scopeRole = ref<string | null>(null)
const schemaJson = ref('')
const jsonError = ref<string | null>(null)
const defs = ref<CustomFieldDef[]>([])
const sample = `{\n  "sections": [\n    { "key": "personal", "fields": ["firstName", "lastName", "dateOfBirth", "nationality"] },\n    { "key": "Additional", "fields": ["cf:passportNumber"] }\n  ],\n  "hidden": ["religion"],\n  "readOnly": ["nationalIdNumber"],\n  "required": ["mobilePhone"]\n}`
async function loadLayouts() {
  layouts.value = (await notify.attempt(() => http.get<Layout[]>(`/config/forms/${entityType.value}`))) ?? []
  defs.value = (await notify.attempt(() => http.get<CustomFieldDef[]>(`/organization/custom-fields/${entityType.value}`))) ?? []
  pickScope()
}
function pickScope() {
  const l = layouts.value.find(x => (x.countryCode ?? null) === scopeCountry.value && (x.role ?? null) === scopeRole.value)
  schemaJson.value = l ? pretty(l.schemaJson) : ''
  jsonError.value = null
}
const pretty = (s: string) => { try { return JSON.stringify(JSON.parse(s), null, 2) } catch { return s } }
const current = computed(() => layouts.value.find(x => (x.countryCode ?? null) === scopeCountry.value && (x.role ?? null) === scopeRole.value) ?? null)
onMounted(async () => {
  countries.value = await resolveOptions('countries')
  roles.value = await resolveOptions('userGroupCodes').catch(() => [])
  loadLayouts()
})
watch(entityType, loadLayouts)
watch([scopeCountry, scopeRole], pickScope)
function validate(): boolean {
  try { JSON.parse(schemaJson.value || '{}'); jsonError.value = null; return true } catch (e) { jsonError.value = (e as Error).message; return false }
}
async function saveLayout() {
  if (!validate()) return
  const ok = await notify.attempt(() => http.put(`/config/forms/${entityType.value}`, { countryCode: scopeCountry.value, role: scopeRole.value, schemaJson: JSON.stringify(JSON.parse(schemaJson.value || '{}')) }), 'common.saved')
  if (ok !== undefined) loadLayouts()
}
async function resetLayout() {
  if (!current.value || !(await notify.ask('admin.confirmResetLayout', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/config/forms/layouts/${current.value!.id}`), 'common.done')) !== undefined) loadLayouts()
}
// Live preview of the custom fields as an employee would see them for the chosen country.
const previewFields = computed<FieldDef[]>(() => customFieldDefs(defs.value, scopeCountry.value))
const previewModel = ref<Model>({})
const entityTypes = [{ value: 'Employee', label: 'Employee' }, { value: 'Asset', label: 'Asset' }]
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.forms')" :subtitle="$t('admin.formsSubtitle')">
      <Select v-model="entityType" :options="entityTypes" option-label="label" option-value="value" class="w-40" />
    </PageHeader>
    <Tabs v-model:value="tab">
      <TabList>
        <Tab v-if="session.can(P.Organization.CustomFieldsManage)" value="fields">{{ $t('org.customFields') }}</Tab>
        <Tab v-if="session.can(P.Settings.FormManage)" value="layouts">{{ $t('admin.layouts') }}</Tab>
      </TabList>
      <TabPanels class="!px-0">
        <TabPanel value="fields"><ResourcePage :key="entityType" :config="fieldsConfig" embedded /></TabPanel>
        <TabPanel value="layouts">
          <div class="grid gap-4 lg:grid-cols-5">
            <div class="hcm-card space-y-3 lg:col-span-3">
              <div class="flex flex-wrap items-center gap-2">
                <Select v-model="scopeCountry" :options="countries" option-label="label" option-value="value" show-clear :placeholder="$t('admin.allCountries')" class="w-48" />
                <Select v-model="scopeRole" :options="roles" option-label="label" option-value="value" show-clear :placeholder="$t('admin.allRoles')" class="w-48" />
                <Tag v-if="current" :value="`v${current.version}`" severity="secondary" />
                <Tag v-if="current?.isSystem" :value="$t('dashboard.system')" severity="info" />
                <span class="flex-1" />
                <Button v-if="!schemaJson" :label="$t('admin.startFromSample')" text size="small" @click="schemaJson = sample" />
                <Button v-if="current && !current.isSystem" :label="$t('admin.reset')" icon="pi pi-undo" text severity="danger" size="small" @click="resetLayout" />
                <Button :label="$t('common.save')" icon="pi pi-check" size="small" :disabled="!schemaJson" @click="saveLayout" />
              </div>
              <Textarea v-model="schemaJson" rows="22" class="w-full font-mono text-xs" dir="ltr" :placeholder="sample" @blur="validate" />
              <Message v-if="jsonError" severity="error" :closable="false">{{ jsonError }}</Message>
              <p class="text-xs text-surface-500">{{ $t('admin.layoutHint') }}</p>
              <div class="flex flex-wrap gap-1"><span class="text-xs text-surface-500">{{ $t('admin.existingLayouts') }}:</span>
                <Tag v-for="l in layouts" :key="l.id" :value="`${l.countryCode ?? '*'} / ${l.role ?? '*'}`" severity="secondary" class="cursor-pointer !text-[11px]" @click="scopeCountry = l.countryCode; scopeRole = l.role" />
              </div>
            </div>
            <div class="hcm-card lg:col-span-2">
              <p class="mb-2 text-sm font-medium">{{ $t('admin.customFieldsPreview') }}</p>
              <DynamicForm v-if="previewFields.length" :fields="previewFields" :model="previewModel" />
              <p v-else class="text-sm text-surface-500">{{ $t('common.noData') }}</p>
            </div>
          </div>
        </TabPanel>
      </TabPanels>
    </Tabs>
  </div>
</template>
