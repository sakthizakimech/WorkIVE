<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import FieldInput from '@/components/FieldInput.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import { http } from '@/api/http'
import type { PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtDateTime } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const rows = ref<Model[]>([])
const total = ref(0)
const page = ref(1)
const status = ref<string | null>(null)
const statusField: FieldDef = { key: 'status', type: 'select', options: 'enum:WorkflowStatus' }
const openWorkflow = ref<string | null>(null)
async function load() {
  const r = await notify.attempt(() => http.get<PagedResult<Model>>('/services/letters', { mine: false, status: status.value, page: page.value, pageSize: 25 }))
  if (r) { rows.value = r.items; total.value = r.total }
}
onMounted(load)
async function regenerate(r: Model) { if ((await notify.attempt(() => http.post(`/services/letters/${r.id}/regenerate`), 'services.regenerated')) !== undefined) load() }
const download = (fid: string) => notify.attempt(() => http.download(`/files/${fid}`))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.letters')">
      <FieldInput v-model="status" :field="statusField" class="!w-44" @update:model-value="page = 1; load()" />
      <RouterLink v-slot="{ navigate }" to="/admin/templates?tab=1" custom><Button :label="$t('admin.documentTemplates')" icon="pi pi-file-edit" outlined @click="navigate" /></RouterLink>
    </PageHeader>
    <div class="hcm-card">
      <DataTable :value="rows" lazy paginator :rows="25" :total-records="total" :first="(page - 1) * 25" size="small" @page="e => { page = e.page + 1; load() }">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="employeeName" :header="$t('fields.employee')" />
        <Column field="templateName" :header="$t('fields.letter')" />
        <Column field="purpose" :header="$t('fields.purpose')" />
        <Column field="addressee" :header="$t('fields.addressee')" />
        <Column :header="$t('fields.createdAt')"><template #body="{ data }">{{ fmtDate(data.createdAt) }}</template></Column>
        <Column :header="$t('fields.generatedAt')"><template #body="{ data }">{{ fmtDateTime(data.generatedAt) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="WorkflowStatus" /></template></Column>
        <Column body-class="text-end whitespace-nowrap">
          <template #body="{ data }">
            <Button v-if="data.generatedFileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="download(data.generatedFileId)" />
            <Button v-if="data.status === 'Approved'" icon="pi pi-refresh" text rounded v-tooltip="$t('services.regenerate')" @click="regenerate(data)" />
            <Button v-if="data.workflowInstanceId" icon="pi pi-sitemap" text rounded :aria-label="$t('workflow.trail')" @click="openWorkflow = data.workflowInstanceId" />
          </template>
        </Column>
      </DataTable>
    </div>
    <WorkflowDialog :instance-id="openWorkflow" @close="openWorkflow = null" @changed="openWorkflow = null; load()" />
  </div>
</template>
