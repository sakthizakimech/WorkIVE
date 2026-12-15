<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import DatePicker from 'primevue/datepicker'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import FieldInput from '@/components/FieldInput.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { AttendanceDay, PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtMinutes, fmtTime, isoDate } from '@/utils/format'
import { exportCsv } from '@/utils/csv'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

const notify = useNotify()
const session = useSession()
const date = ref(new Date())
const departmentId = ref<string | null>(null)
const status = ref<string | null>(null)
const search = ref('')
const rows = ref<AttendanceDay[]>([])
const total = ref(0)
const page = ref(1)
const pageSize = ref(50)
const loading = ref(false)
const summary = ref<Model | null>(null)
async function load() {
  loading.value = true
  try {
    const d = isoDate(date.value)
    const [r, s] = await Promise.all([
      http.get<PagedResult<AttendanceDay>>('/attendance/register', { date: d, departmentId: departmentId.value, status: status.value, search: search.value || null, page: page.value, pageSize: pageSize.value }),
      http.get<Model>('/attendance/day-summary', { date: d, departmentId: departmentId.value }).catch(() => null)
    ])
    rows.value = r.items; total.value = r.total; summary.value = s
  } catch (e) { notify.error(e) } finally { loading.value = false }
}
onMounted(load)

const edit = ref<Model | null>(null)
const editFields: FieldDef[] = [{ key: 'checkIn', type: 'time' }, { key: 'checkOut', type: 'time' }, { key: 'reason', type: 'textarea', required: true, span: 2 }]
function openEdit(r: AttendanceDay) {
  const t = (v: string | null) => (v ? new Date(v).toTimeString().slice(0, 5) : null)
  edit.value = { employeeId: r.employeeId, employeeName: r.employeeName, workDate: r.workDate, checkIn: t(r.firstInUtc), checkOut: t(r.lastOutUtc), reason: '' }
}
async function saveEdit() {
  const ok = await notify.attempt(() => http.put('/attendance/records', edit.value), 'common.saved')
  if (ok !== undefined) { edit.value = null; load() }
}
const ot = ref<{ row: AttendanceDay; minutes: number } | null>(null)
async function approveOt() {
  const ok = await notify.attempt(() => http.post(`/attendance/records/${ot.value!.row.id}/overtime`, { approvedMinutes: ot.value!.minutes }), 'attendance.overtimeApproved')
  if (ok !== undefined) { ot.value = null; load() }
}
async function process() {
  const n = await notify.attempt(() => http.post<number>('/attendance/process', { date: isoDate(date.value) }))
  if (n !== undefined) { notify.success('attendance.processed', { count: n }); load() }
}
const exportRows = () => exportCsv(`attendance-${isoDate(date.value)}`, ['employeeName', 'shiftName', 'firstInUtc', 'lastOutUtc', 'workedMinutes', 'lateMinutes', 'overtimeMinutes', 'status'].map(key => ({ key, label: key })), rows.value as unknown as Model[])
const statusField: FieldDef = { key: 'status', type: 'select', options: 'enum:AttendanceStatus' }
const deptField: FieldDef = { key: 'departmentId', type: 'select', options: 'departments' }
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.attendanceRecords')">
      <Button icon="pi pi-download" outlined :aria-label="$t('common.export')" @click="exportRows" />
      <Button v-if="session.can(P.Attendance.Edit)" :label="$t('attendance.process')" icon="pi pi-cog" outlined @click="process" />
    </PageHeader>
    <div v-if="summary" class="mb-4 grid grid-cols-3 gap-3 sm:grid-cols-6">
      <div v-for="k in ['present', 'late', 'absent', 'onLeave', 'halfDay', 'weeklyOff']" :key="k" class="hcm-card !p-3 text-center">
        <p class="text-2xl font-semibold">{{ summary[k] }}</p><p class="text-xs text-surface-500">{{ $t(`attendance.${k}`) }}</p>
      </div>
    </div>
    <div class="hcm-card mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
      <div><label class="hcm-label">{{ $t('fields.date') }}</label><DatePicker v-model="date" date-format="dd M yy" class="w-full" :max-date="new Date()" /></div>
      <div><label class="hcm-label">{{ $t('fields.departmentId') }}</label><FieldInput v-model="departmentId" :field="deptField" /></div>
      <div><label class="hcm-label">{{ $t('fields.status') }}</label><FieldInput v-model="status" :field="statusField" /></div>
      <div><label class="hcm-label">{{ $t('common.search') }}</label><InputText v-model="search" class="w-full" @keyup.enter="page = 1; load()" /></div>
      <div class="flex items-end"><Button :label="$t('common.apply')" icon="pi pi-filter" class="w-full" @click="page = 1; load()" /></div>
    </div>
    <div class="hcm-card">
      <DataTable :value="rows" lazy paginator :rows="pageSize" :total-records="total" :first="(page - 1) * pageSize" :rows-per-page-options="[25, 50, 100, 200]" :loading="loading" size="small" @page="e => { page = e.page + 1; pageSize = e.rows; load() }">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="employeeName" :header="$t('fields.employee')" />
        <Column field="shiftName" :header="$t('fields.shift')" />
        <Column :header="$t('attendance.firstIn')"><template #body="{ data }">{{ fmtTime(data.firstInUtc) }}</template></Column>
        <Column :header="$t('attendance.lastOut')"><template #body="{ data }">{{ fmtTime(data.lastOutUtc) }}</template></Column>
        <Column :header="$t('attendance.worked')"><template #body="{ data }">{{ fmtMinutes(data.workedMinutes) }}</template></Column>
        <Column :header="$t('attendance.late')"><template #body="{ data }">{{ data.lateMinutes ? fmtMinutes(data.lateMinutes) : '' }}</template></Column>
        <Column :header="$t('attendance.overtime')"><template #body="{ data }"><span v-if="data.overtimeMinutes">{{ fmtMinutes(data.overtimeMinutes) }}<span class="text-xs text-surface-500"> ({{ $t('attendance.approvedShort') }} {{ fmtMinutes(data.approvedOvertimeMinutes) }})</span></span></template></Column>
        <Column :header="$t('fields.status')">
          <template #body="{ data }"><span class="flex items-center gap-1"><StatusTag :value="data.status" enum-name="AttendanceStatus" /><i v-if="data.hasGeofenceViolation" v-tooltip="$t('attendance.outsideGeofence')" class="pi pi-map-marker text-red-500" /><i v-if="data.isLocked" class="pi pi-lock text-surface-400" /></span></template>
        </Column>
        <Column body-class="text-end whitespace-nowrap">
          <template #body="{ data }">
            <Button v-if="data.overtimeMinutes && data.id && session.can(P.Attendance.OvertimeApprove) && !data.isLocked" icon="pi pi-clock" text rounded v-tooltip="$t('attendance.approveOvertime')" @click="ot = { row: data, minutes: data.overtimeMinutes }" />
            <Button v-if="session.can(P.Attendance.Edit) && !data.isLocked" icon="pi pi-pencil" text rounded :aria-label="$t('common.edit')" @click="openEdit(data)" />
          </template>
        </Column>
      </DataTable>
    </div>
    <Dialog :visible="!!edit" modal :header="`${$t('attendance.editRecord')} — ${edit?.employeeName ?? ''}`" :style="{ width: '30rem' }" @update:visible="v => !v && (edit = null)">
      <DynamicForm v-if="edit" :fields="editFields" :model="edit" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="edit = null" /><Button :label="$t('common.save')" :disabled="!edit?.reason" @click="saveEdit" /></template>
    </Dialog>
    <Dialog :visible="!!ot" modal :header="$t('attendance.approveOvertime')" :style="{ width: '24rem' }" @update:visible="v => !v && (ot = null)">
      <div v-if="ot"><label class="hcm-label">{{ $t('attendance.approvedMinutes') }}</label><InputNumber v-model="ot.minutes" :min="0" :max="ot.row.overtimeMinutes" class="w-full" input-class="w-full" /></div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="ot = null" /><Button :label="$t('workflow.approve')" @click="approveOt" /></template>
    </Dialog>
  </div>
</template>
