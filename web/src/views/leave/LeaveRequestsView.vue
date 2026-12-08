<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import FieldInput from '@/components/FieldInput.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import { http } from '@/api/http'
import type { LeaveRequest, PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtNumber } from '@/utils/format'
import { exportCsv } from '@/utils/csv'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

const notify = useNotify()
const session = useSession()
const rows = ref<LeaveRequest[]>([])
const total = ref(0)
const page = ref(1)
const pageSize = ref(25)
const loading = ref(false)
const filters = reactive<Model>({ status: null, leaveTypeId: null, departmentId: null, from: null, to: null })
const filterFields: FieldDef[] = [
  { key: 'status', type: 'select', options: 'enum:WorkflowStatus' }, { key: 'leaveTypeId', type: 'select', options: 'leaveTypes' },
  { key: 'departmentId', type: 'select', options: 'departments' }, { key: 'from', type: 'date' }, { key: 'to', type: 'date' }
]
const openId = ref<string | null>(null)
async function load() {
  loading.value = true
  try {
    const r = await http.get<PagedResult<LeaveRequest>>('/leave/requests', { ...filters, page: page.value, pageSize: pageSize.value })
    rows.value = r.items; total.value = r.total
  } catch (e) { notify.error(e) } finally { loading.value = false }
}
onMounted(load)
function onPage(e: { page: number; rows: number }) { page.value = e.page + 1; pageSize.value = e.rows; load() }

// Apply on behalf of an employee (HR)
const applyDialog = ref(false)
const apply = ref<Model>({})
const applyFields: FieldDef[] = [
  { key: 'employeeId', type: 'employee', required: true, span: 2 }, { key: 'leaveTypeId', type: 'select', options: 'leaveTypes', required: true, span: 2 },
  { key: 'startDate', type: 'date', required: true }, { key: 'endDate', type: 'date', required: true },
  { key: 'startSession', type: 'select', options: 'enum:HalfDaySession', default: 'None' }, { key: 'endSession', type: 'select', options: 'enum:HalfDaySession', default: 'None' },
  { key: 'reason', type: 'textarea', span: 2 }
]
async function submitApply() {
  const ok = await notify.attempt(() => http.post('/leave/requests', { startSession: 'None', endSession: 'None', ...apply.value }), 'leave.applied')
  if (ok !== undefined) { applyDialog.value = false; load() }
}
async function cancel(r: LeaveRequest) {
  if (!(await notify.ask('leave.confirmCancel', { danger: true }))) return
  await notify.attempt(() => http.post(`/leave/requests/${r.id}/cancel`, { reason: 'Cancelled by HR' }), 'leave.cancelled')
  load()
}
function exportRows() {
  exportCsv('leave-requests', ['employeeName', 'leaveTypeName', 'startDate', 'endDate', 'days', 'status', 'reason'].map(key => ({ key, label: key })), rows.value as unknown as Record<string, unknown>[])
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.leaveRequests')">
      <Button icon="pi pi-download" outlined :aria-label="$t('common.export')" @click="exportRows" />
      <Button v-if="session.can(P.Leave.RequestApprove)" :label="$t('leave.applyForEmployee')" icon="pi pi-plus" @click="apply = {}; applyDialog = true" />
    </PageHeader>
    <div class="hcm-card mb-4 grid gap-3 sm:grid-cols-3 lg:grid-cols-6">
      <div v-for="f in filterFields" :key="f.key"><label class="hcm-label">{{ $t(`fields.${f.key}`) }}</label><FieldInput v-model="filters[f.key]" :field="f" /></div>
      <div class="flex items-end"><Button :label="$t('common.apply')" icon="pi pi-filter" class="w-full" @click="page = 1; load()" /></div>
    </div>
    <div class="hcm-card">
      <DataTable :value="rows" lazy paginator :rows="pageSize" :total-records="total" :first="(page - 1) * pageSize" :rows-per-page-options="[25, 50, 100]" :loading="loading" size="small" row-hover @page="onPage">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="employeeName" :header="$t('fields.employee')" />
        <Column :header="$t('fields.leaveType')"><template #body="{ data }"><span class="inline-flex items-center gap-2"><span class="h-2.5 w-2.5 rounded-full" :style="{ background: data.color }" />{{ data.leaveTypeName }}</span></template></Column>
        <Column :header="$t('fields.dates')"><template #body="{ data }">{{ fmtDate(data.startDate) }} – {{ fmtDate(data.endDate) }}</template></Column>
        <Column :header="$t('fields.days')"><template #body="{ data }">{{ fmtNumber(data.days, 1) }}</template></Column>
        <Column field="reason" :header="$t('fields.reason')" />
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="WorkflowStatus" /></template></Column>
        <Column body-class="text-end whitespace-nowrap">
          <template #body="{ data }">
            <Button v-if="data.workflowInstanceId" icon="pi pi-sitemap" text rounded :aria-label="$t('workflow.trail')" @click="openId = data.workflowInstanceId" />
            <Button v-if="['Submitted', 'InProgress', 'Approved'].includes(data.status) && session.can(P.Leave.RequestCancel)" icon="pi pi-times" text rounded severity="danger" :aria-label="$t('common.cancel')" @click="cancel(data)" />
          </template>
        </Column>
      </DataTable>
    </div>
    <WorkflowDialog :instance-id="openId" @close="openId = null" @changed="openId = null; load()" />
    <Dialog v-model:visible="applyDialog" modal :header="$t('leave.applyForEmployee')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }">
      <DynamicForm :fields="applyFields" :model="apply" />
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="applyDialog = false" />
        <Button :label="$t('common.submit')" :disabled="!apply.employeeId || !apply.leaveTypeId || !apply.startDate || !apply.endDate" @click="submitApply" />
      </template>
    </Dialog>
  </div>
</template>
