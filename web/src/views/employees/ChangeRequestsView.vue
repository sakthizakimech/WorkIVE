<script setup lang="ts">
import { onMounted, ref } from 'vue'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import ApprovalsView from '@/views/ApprovalsView.vue'
import { http } from '@/api/http'
import type { CursorPage } from '@/api/types'
import type { Model } from '@/resources/types'
import { fmtDateTime } from '@/utils/format'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

const session = useSession()
const mine = ref<Model[]>([])
const openId = ref<string | null>(null)
async function load() {
  const p = await http.get<CursorPage<Model>>('/me/requests', { take: 50 }).catch(() => ({ items: [] as Model[] }))
  mine.value = p.items.filter(i => i.subjectType === 'EmployeeChange')
}
onMounted(load)
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.changeRequests')" :subtitle="$t('employees.changeRequestsSubtitle')" />
    <template v-if="session.can(P.Employees.ChangeApprove)">
      <h3 class="mb-2 font-semibold">{{ $t('workflow.awaitingMe') }}</h3>
      <ApprovalsView subject="EmployeeChange" embedded class="mb-6" />
    </template>
    <div class="hcm-card">
      <h3 class="mb-3 font-semibold">{{ $t('employees.myChangeRequests') }}</h3>
      <DataTable :value="mine" size="small" row-hover class="cursor-pointer" @row-click="e => (openId = e.data.id)">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="title" :header="$t('fields.title')" />
        <Column field="summary" :header="$t('fields.details')" />
        <Column :header="$t('fields.submittedAt')"><template #body="{ data }">{{ fmtDateTime(data.submittedAt) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="WorkflowStatus" /></template></Column>
      </DataTable>
    </div>
    <WorkflowDialog :instance-id="openId" @close="openId = null" @changed="openId = null; load()" />
  </div>
</template>

