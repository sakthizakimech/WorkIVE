<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Textarea from 'primevue/textarea'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import FieldInput from '@/components/FieldInput.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import { http } from '@/api/http'
import type { PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtDateTime, loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
const notify = useNotify()
const rows = ref<Model[]>([])
const total = ref(0)
const page = ref(1)
const filters = reactive<Model>({ requestTypeId: null, status: null, search: '' })
const typeField: FieldDef = { key: 'requestTypeId', type: 'select', options: async () => (await http.get<Model[]>('/services/types')).map(x => ({ value: x.id, label: loc(x.name) })) }
const statusField: FieldDef = { key: 'status', type: 'select', options: 'enum:WorkflowStatus' }
async function load() {
  const r = await notify.attempt(() => http.get<PagedResult<Model>>('/services/requests', { ...filters, search: filters.search || null, mine: false, page: page.value, pageSize: 25 }))
  if (r) { rows.value = r.items; total.value = r.total }
}
onMounted(load)
const detail = ref<Model | null>(null)
const resolution = ref('')
const openWorkflow = ref<string | null>(null)
async function open(r: Model) { detail.value = await http.get<Model>(`/services/requests/${r.id}`); resolution.value = detail.value.resolution ?? '' }
const payload = (json: string) => { try { return Object.entries(JSON.parse(json) as Model) } catch { return [] } }
async function resolve() {
  const ok = await notify.attempt(() => http.post(`/services/requests/${detail.value!.id}/resolve`, { resolution: resolution.value }), 'services.resolved')
  if (ok !== undefined) { detail.value = null; load() }
}
const download = (fid: string) => notify.attempt(() => http.download(`/files/${fid}`))
const label = (k: string) => (t(`fields.${k}`))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.serviceRequests')" />
    <div class="hcm-card mb-4 grid gap-3 sm:grid-cols-4">
      <div><label class="hcm-label">{{ $t('common.search') }}</label><InputText v-model="filters.search" class="w-full" @keyup.enter="page = 1; load()" /></div>
      <div><label class="hcm-label">{{ $t('fields.type') }}</label><FieldInput v-model="filters.requestTypeId" :field="typeField" /></div>
      <div><label class="hcm-label">{{ $t('fields.status') }}</label><FieldInput v-model="filters.status" :field="statusField" /></div>
      <div class="flex items-end"><Button :label="$t('common.apply')" icon="pi pi-filter" class="w-full" @click="page = 1; load()" /></div>
    </div>
    <div class="hcm-card">
      <DataTable :value="rows" lazy paginator :rows="25" :total-records="total" :first="(page - 1) * 25" size="small" row-hover class="cursor-pointer" @page="e => { page = e.page + 1; load() }" @row-click="e => open(e.data)">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="number" :header="$t('fields.number')" />
        <Column field="requestTypeName" :header="$t('fields.type')" />
        <Column field="employeeName" :header="$t('fields.employee')" />
        <Column :header="$t('fields.createdAt')"><template #body="{ data }">{{ fmtDate(data.createdAt) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.closedAt ? 'Closed' : data.status" enum-name="WorkflowStatus" /></template></Column>
      </DataTable>
    </div>
    <Dialog :visible="!!detail" modal :header="detail ? `${detail.number} · ${detail.requestTypeName}` : ''" :style="{ width: '36rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="v => !v && (detail = null)">
      <template v-if="detail">
        <p class="mb-3 text-sm text-surface-500">{{ detail.employeeName }} · {{ fmtDateTime(detail.createdAt) }} · <StatusTag :value="detail.status" enum-name="WorkflowStatus" /></p>
        <dl class="mb-4 space-y-2 text-sm"><div v-for="[k, v] in payload(detail.payloadJson)" :key="k"><dt class="text-surface-500">{{ label(k) }}</dt><dd class="whitespace-pre-wrap">{{ v }}</dd></div></dl>
        <div v-if="detail.attachmentFileIds.length" class="mb-4 flex flex-wrap gap-2"><Button v-for="(f, i) in detail.attachmentFileIds" :key="f" :label="`${$t('common.attachment')} ${Number(i) + 1}`" icon="pi pi-paperclip" size="small" outlined @click="download(f)" /></div>
        <label class="hcm-label">{{ $t('fields.resolution') }}</label>
        <Textarea v-model="resolution" rows="3" class="w-full" :disabled="!!detail.closedAt" />
      </template>
      <template #footer>
        <Button v-if="detail?.workflowInstanceId" :label="$t('workflow.trail')" icon="pi pi-sitemap" text @click="openWorkflow = detail!.workflowInstanceId" />
        <Button :label="$t('common.close')" text severity="secondary" @click="detail = null" />
        <Button v-if="!detail?.closedAt" :label="$t('services.resolve')" icon="pi pi-check" :disabled="!resolution" @click="resolve" />
      </template>
    </Dialog>
    <WorkflowDialog :instance-id="openWorkflow" @close="openWorkflow = null" @changed="openWorkflow = null; load()" />
  </div>
</template>
