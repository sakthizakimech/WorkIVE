<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import ApprovalsView from '@/views/ApprovalsView.vue'
import { http } from '@/api/http'
import type { CursorPage } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDateTime, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

const notify = useNotify()
const session = useSession()
const mine = ref<Model[]>([])
const openId = ref<string | null>(null)
const dialog = ref(false)
const model = ref<Model>({})
const fields: FieldDef[] = [{ key: 'workDate', type: 'date', required: true, span: 2 }, { key: 'checkIn', type: 'time' }, { key: 'checkOut', type: 'time' }, { key: 'reason', type: 'textarea', required: true, span: 2 }]
async function load() {
  const p = await http.get<CursorPage<Model>>('/me/requests', { take: 50 }).catch(() => ({ items: [] as Model[] }))
  mine.value = p.items.filter(i => i.subjectType === 'AttendanceRegularization')
}
onMounted(load)
async function submit() {
  const ok = await notify.attempt(() => http.post('/me/attendance/regularizations', model.value), 'attendance.regularizationSubmitted')
  if (ok !== undefined) { dialog.value = false; load() }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.regularizations')" :subtitle="$t('attendance.regularizationsSubtitle')">
      <Button :label="$t('attendance.regularize')" icon="pi pi-plus" @click="model = { workDate: isoDate(new Date()) }; dialog = true" />
    </PageHeader>
    <template v-if="session.can(P.Attendance.RegularizeApprove)">
      <h3 class="mb-2 font-semibold">{{ $t('workflow.awaitingMe') }}</h3>
      <ApprovalsView subject="AttendanceRegularization" embedded class="mb-6" />
    </template>
    <div class="hcm-card">
      <h3 class="mb-3 font-semibold">{{ $t('attendance.myRegularizations') }}</h3>
      <DataTable :value="mine" size="small" row-hover class="cursor-pointer" @row-click="e => (openId = e.data.id)">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="title" :header="$t('fields.title')" />
        <Column field="summary" :header="$t('fields.details')" />
        <Column :header="$t('fields.submittedAt')"><template #body="{ data }">{{ fmtDateTime(data.submittedAt) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="WorkflowStatus" /></template></Column>
      </DataTable>
    </div>
    <WorkflowDialog :instance-id="openId" @close="openId = null" @changed="openId = null; load()" />
    <Dialog v-model:visible="dialog" modal :header="$t('attendance.regularize')" :style="{ width: '30rem' }" :breakpoints="{ '640px': '96vw' }">
      <DynamicForm :fields="fields" :model="model" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = false" /><Button :label="$t('common.submit')" :disabled="!model.workDate || !model.reason" @click="submit" /></template>
    </Dialog>
  </div>
</template>
