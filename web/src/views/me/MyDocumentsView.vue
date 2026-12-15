<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Tag from 'primevue/tag'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import StatusTag from '@/components/StatusTag.vue'
import { http } from '@/api/http'
import type { Model } from '@/resources/types'
import { fmtDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'

const notify = useNotify()
const session = useSession()
const docs = ref<Model[]>([])
const contracts = ref<Model[]>([])
const exports = ref<Model[]>([])
onMounted(async () => {
  if (session.me?.employeeId) {
    const e = await notify.attempt(() => http.get<Model>(`/employees/${session.me!.employeeId}`))
    if (e) { docs.value = e.documents; contracts.value = e.contracts }
  }
  exports.value = await http.get<Model[]>('/me/exports').catch(() => [])
})
const download = (id: string) => notify.attempt(() => http.download(`/files/${id}`))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myDocuments')" :subtitle="$t('documents.subtitle')" />
    <EmptyState v-if="!session.me?.employeeId" icon="pi pi-folder-open" :title="$t('documents.noEmployee')" />
    <template v-else>
      <div class="hcm-card">
        <h3 class="mb-3 font-semibold">{{ $t('documents.identity') }}</h3>
        <DataTable :value="docs" size="small">
          <template #empty>{{ $t('common.nothingHere') }}</template>
          <Column field="documentType" :header="$t('fields.documentType')" />
          <Column :header="$t('fields.number')"><template #body="{ data }"><span dir="ltr">{{ data.number }}</span></template></Column>
          <Column field="issuingCountry" :header="$t('fields.issuingCountry')" />
          <Column :header="$t('fields.expiryDate')">
            <template #body="{ data }">{{ fmtDate(data.expiryDate) }}
              <Tag v-if="data.isExpired" :value="$t('documents.expired')" severity="danger" class="ms-1 !text-[10px]" />
              <Tag v-else-if="data.daysToExpiry !== null && data.daysToExpiry <= 60" :value="$t('documents.expiresIn', { days: data.daysToExpiry })" severity="warn" class="ms-1 !text-[10px]" />
            </template>
          </Column>
          <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.fileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="download(data.fileId)" /></template></Column>
        </DataTable>
      </div>
      <div class="hcm-card mt-4">
        <h3 class="mb-3 font-semibold">{{ $t('documents.contracts') }}</h3>
        <DataTable :value="contracts" size="small">
          <template #empty>{{ $t('common.nothingHere') }}</template>
          <Column field="contractNumber" :header="$t('fields.contractNumber')" />
          <Column :header="$t('fields.contractType')"><template #body="{ data }">{{ $t(`enums.ContractType.${data.contractType}`) }}</template></Column>
          <Column :header="$t('fields.effectiveFrom')"><template #body="{ data }">{{ fmtDate(data.effectiveFrom) }}</template></Column>
          <Column :header="$t('fields.effectiveTo')"><template #body="{ data }">{{ fmtDate(data.effectiveTo) || '—' }}</template></Column>
          <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.documentFileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="download(data.documentFileId)" /></template></Column>
        </DataTable>
      </div>
    </template>
    <div v-if="exports.length" class="hcm-card mt-4">
      <h3 class="mb-3 font-semibold">{{ $t('documents.exports') }}</h3>
      <DataTable :value="exports" size="small">
        <Column field="reportCode" :header="$t('fields.report')" />
        <Column field="format" :header="$t('fields.format')" />
        <Column :header="$t('fields.createdAt')"><template #body="{ data }">{{ fmtDate(data.createdAt) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="ExportJobStatus" /></template></Column>
        <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.resultFileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="download(data.resultFileId)" /></template></Column>
      </DataTable>
    </div>
  </div>
</template>
