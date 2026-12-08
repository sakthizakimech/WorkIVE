<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import { http } from '@/api/http'
import type { CursorPage, PagedResult } from '@/api/types'
import type { FieldDef, FieldType, Model } from '@/resources/types'
import { fmtDate, fmtDateTime, loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useI18n } from 'vue-i18n'

interface RequestType { id: string; code: string; name: Record<string, string>; icon: string; category: string; formSchemaJson: string; isActive: boolean }
interface SchemaField { key: string; label: Record<string, string> | string; type: string; required?: boolean; options?: string[] }
const { t } = useI18n()
const route = useRoute()
const notify = useNotify()
const tab = ref(String(route.query.tab ?? 'workflow'))
const workflows = ref<Model[]>([])
const wfCursor = ref<string | null>(null)
const services = ref<Model[]>([])
const letters = ref<Model[]>([])
const types = ref<RequestType[]>([])
const templates = ref<{ id: string; name: string; language: string; requiresApproval: boolean }[]>([])
const openId = ref<string | null>(null)

async function loadWorkflows(more = false) {
  const p = await http.get<CursorPage<Model>>('/me/requests', { cursor: more ? wfCursor.value : null, take: 25 })
  workflows.value = more ? [...workflows.value, ...p.items] : p.items
  wfCursor.value = p.hasMore ? p.nextCursor : null
}
const loadServices = async () => (services.value = (await http.get<PagedResult<Model>>('/services/requests', { mine: true, pageSize: 100 })).items)
const loadLetters = async () => (letters.value = (await http.get<PagedResult<Model>>('/services/letters', { mine: true, pageSize: 100 })).items)
onMounted(() => {
  loadWorkflows().catch(notify.error); loadServices().catch(() => {}); loadLetters().catch(() => {})
  http.get<RequestType[]>('/services/types').then(r => (types.value = r.filter(x => x.isActive))).catch(() => {})
  http.get<typeof templates.value>('/services/letter-templates').then(r => (templates.value = r)).catch(() => {})
})

// ---- New service request ----
const srType = ref<RequestType | null>(null)
const srModel = ref<Model>({})
const srFiles = ref<string[]>([])
const srFields = computed<FieldDef[]>(() => {
  if (!srType.value) return []
  try {
    const schema = JSON.parse(srType.value.formSchemaJson) as { fields?: SchemaField[] }
    return (schema.fields ?? []).map(f => {
      const type: FieldType = f.type === 'select' && f.options?.length ? 'select' : (['text', 'textarea', 'number', 'date', 'bool', 'email'].includes(f.type) ? f.type : 'text') as FieldType
      return { key: f.key, label: typeof f.label === 'string' ? f.label : loc(f.label), type, required: f.required, span: f.type === 'textarea' ? 2 : 1, options: f.options?.map(o => ({ label: o, value: o })) }
    })
  } catch { return [] }
})
function startService(rt: RequestType) { srType.value = rt; srModel.value = {}; srFiles.value = [] }
async function attach(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  if (!file) return
  const f = await notify.attempt(() => http.upload<{ id: string }>('/files', file, { category: 'service-request' }))
  if (f) srFiles.value.push(f.id)
}
const srValid = computed(() => srFields.value.every(f => !f.required || (srModel.value[f.key] !== undefined && srModel.value[f.key] !== '' && srModel.value[f.key] !== null)))
async function submitService() {
  const ok = await notify.attempt(() => http.post('/services/requests', { requestTypeId: srType.value!.id, payloadJson: JSON.stringify(srModel.value), attachmentFileIds: srFiles.value }), 'services.submitted')
  if (ok !== undefined) { srType.value = null; tab.value = 'services'; loadServices(); loadWorkflows() }
}
function payloadText(json: string) {
  try { return Object.entries(JSON.parse(json) as Model).map(([k, v]) => `${t(`fields.${k}`)}: ${v}`).join(' · ') } catch { return '' }
}

// ---- Letters ----
const letterDialog = ref(false)
const letter = ref<Model>({})
const letterFields = computed<FieldDef[]>(() => [
  { key: 'templateId', type: 'select', required: true, options: templates.value.map(x => ({ label: `${x.name} (${x.language})`, value: x.id })), span: 2 },
  { key: 'purpose', type: 'text', required: true, span: 2 }, { key: 'addressee', type: 'text', span: 2, hint: t('services.addresseeHint') }
])
async function requestLetter() {
  const ok = await notify.attempt(() => http.post('/services/letters', letter.value), 'services.letterRequested')
  if (ok !== undefined) { letterDialog.value = false; loadLetters(); loadWorkflows() }
}
const downloadFile = (id: string) => notify.attempt(() => http.download(`/files/${id}`))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myRequests')">
      <Button :label="$t('services.requestLetter')" icon="pi pi-file" outlined :disabled="!templates.length" @click="letter = {}; letterDialog = true" />
    </PageHeader>
    <div v-if="types.length" class="mb-5 grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
      <button v-for="rt in types" :key="rt.id" type="button" class="hcm-card flex flex-col items-center gap-2 !p-4 text-center transition hover:-translate-y-0.5 hover:shadow-md" @click="startService(rt)">
        <i :class="rt.icon || 'pi pi-inbox'" class="text-2xl text-primary-500" /><span class="text-sm font-medium">{{ loc(rt.name) }}</span>
        <span class="text-xs text-surface-500">{{ rt.category }}</span>
      </button>
    </div>
    <Tabs v-model:value="tab">
      <TabList><Tab value="workflow">{{ $t('services.allRequests') }}</Tab><Tab value="services">{{ $t('nav.serviceRequests') }}</Tab><Tab value="letters">{{ $t('nav.letters') }}</Tab></TabList>
      <TabPanels class="!px-0">
        <TabPanel value="workflow">
          <DataTable :value="workflows" size="small" row-hover class="cursor-pointer" @row-click="e => (openId = e.data.id)">
            <template #empty>{{ $t('common.nothingHere') }}</template>
            <Column :header="$t('fields.type')"><template #body="{ data }">{{ $t(`enums.WorkflowSubjectType.${data.subjectType}`) }}</template></Column>
            <Column field="title" :header="$t('fields.title')" />
            <Column :header="$t('fields.submittedAt')"><template #body="{ data }">{{ fmtDateTime(data.submittedAt) }}</template></Column>
            <Column :header="$t('workflow.progress')"><template #body="{ data }">{{ data.currentSequence }}/{{ data.totalSequences }}</template></Column>
            <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="WorkflowStatus" /></template></Column>
          </DataTable>
          <div v-if="wfCursor" class="mt-3 text-center"><Button :label="$t('common.loadMore')" text @click="loadWorkflows(true)" /></div>
        </TabPanel>
        <TabPanel value="services">
          <DataTable :value="services" size="small">
            <template #empty>{{ $t('common.nothingHere') }}</template>
            <Column field="number" :header="$t('fields.number')" />
            <Column field="requestTypeName" :header="$t('fields.type')" />
            <Column :header="$t('fields.details')"><template #body="{ data }"><span class="line-clamp-2 text-sm">{{ payloadText(data.payloadJson) }}</span></template></Column>
            <Column :header="$t('fields.createdAt')"><template #body="{ data }">{{ fmtDate(data.createdAt) }}</template></Column>
            <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="WorkflowStatus" /></template></Column>
            <Column field="resolution" :header="$t('fields.resolution')" />
            <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.workflowInstanceId" icon="pi pi-sitemap" text rounded :aria-label="$t('workflow.trail')" @click="openId = data.workflowInstanceId" /></template></Column>
          </DataTable>
        </TabPanel>
        <TabPanel value="letters">
          <DataTable :value="letters" size="small">
            <template #empty>{{ $t('common.nothingHere') }}</template>
            <Column field="templateName" :header="$t('fields.letter')" />
            <Column field="purpose" :header="$t('fields.purpose')" />
            <Column :header="$t('fields.createdAt')"><template #body="{ data }">{{ fmtDate(data.createdAt) }}</template></Column>
            <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="WorkflowStatus" /></template></Column>
            <Column body-class="text-end">
              <template #body="{ data }">
                <Button v-if="data.generatedFileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="downloadFile(data.generatedFileId)" />
                <Button v-if="data.workflowInstanceId" icon="pi pi-sitemap" text rounded :aria-label="$t('workflow.trail')" @click="openId = data.workflowInstanceId" />
              </template>
            </Column>
          </DataTable>
        </TabPanel>
      </TabPanels>
    </Tabs>

    <WorkflowDialog :instance-id="openId" @close="openId = null" @changed="openId = null; loadWorkflows(); loadServices(); loadLetters()" />
    <Dialog :visible="!!srType" modal :header="srType ? loc(srType.name) : ''" :style="{ width: '36rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="v => !v && (srType = null)">
      <DynamicForm :fields="srFields" :model="srModel" />
      <div class="mt-3 flex items-center gap-2 text-sm">
        <label class="cursor-pointer text-primary-600"><i class="pi pi-paperclip" /> {{ $t('common.attachFile') }}<input type="file" class="hidden" @change="attach" /></label>
        <span v-if="srFiles.length" class="text-surface-500">{{ $t('common.filesAttached', { count: srFiles.length }) }}</span>
      </div>
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="srType = null" />
        <Button :label="$t('common.submit')" :disabled="!srValid" @click="submitService" />
      </template>
    </Dialog>
    <Dialog v-model:visible="letterDialog" modal :header="$t('services.requestLetter')" :style="{ width: '30rem' }" :breakpoints="{ '640px': '96vw' }">
      <DynamicForm :fields="letterFields" :model="letter" />
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="letterDialog = false" />
        <Button :label="$t('common.submit')" :disabled="!letter.templateId || !letter.purpose" @click="requestLetter" />
      </template>
    </Dialog>
  </div>
</template>
