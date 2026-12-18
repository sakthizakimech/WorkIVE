<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import Tag from 'primevue/tag'
import Message from 'primevue/message'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import EmployeePicker from '@/components/EmployeePicker.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtMoney, monthName } from '@/utils/format'
import { exportCsv } from '@/utils/csv'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const now = new Date()
const year = ref(now.getFullYear())
const month = ref(now.getMonth() + 1)
const years = Array.from({ length: 4 }, (_, i) => now.getFullYear() + 1 - i)
const months = Array.from({ length: 12 }, (_, i) => ({ label: monthName(i + 1), value: i + 1 }))
const rows = ref<Model[]>([])
const load = async () => (rows.value = (await notify.attempt(() => http.get<Model[]>('/payroll/adjustments', { year: year.value, month: month.value }))) ?? [])
onMounted(load)
const dialog = ref<Model | null>(null)
const fields: FieldDef[] = [
  { key: 'employeeId', type: 'employee', required: true, span: 2 }, { key: 'componentCode', type: 'select', options: 'payComponents', required: true },
  { key: 'amount', type: 'decimal', required: true }, { key: 'months', type: 'number', min: 1, max: 60, default: 1, hint: 'hints.adjustmentMonths', showWhen: m => !m.isRetro },
  { key: 'reason', required: true, span: 2 }, { key: 'isRetro', type: 'bool' },
  { key: 'retroFrom', type: 'date', showWhen: m => !!m.isRetro }, { key: 'retroTo', type: 'date', showWhen: m => !!m.isRetro }
]
async function save() {
  const ok = await notify.attempt(() => http.post('/payroll/adjustments', { ...dialog.value, months: dialog.value!.isRetro ? 1 : dialog.value!.months || 1, year: year.value, month: month.value }), 'common.saved')
  if (ok !== undefined) { dialog.value = null; load() }
}
async function remove(r: Model) {
  if (!(await notify.ask('common.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/payroll/adjustments/${r.id}`), 'common.deleted')) !== undefined) load()
}
const importResult = ref<{ imported: number; errors: string[] } | null>(null)
async function importFile(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  ;(e.target as HTMLInputElement).value = ''
  if (!file) return
  importResult.value = (await notify.attempt(() => http.upload<{ imported: number; errors: string[] }>('/payroll/adjustments/import', file, { year: String(year.value), month: String(month.value) }))) ?? null
  load()
}
interface ArrearsLine { year: number; month: number; componentCode: string; componentName: string; paid: number; due: number; difference: number }
interface ArrearsPreview { employeeId: string; employeeName: string; currency: string; lines: ArrearsLine[]; total: number }
const arrearsOpen = ref(false)
const arrearsEmployee = ref<string | null>(null)
const arrears = ref<ArrearsPreview | null>(null)
async function previewArrears(id: string | null) {
  arrears.value = null
  if (id) arrears.value = (await notify.attempt(() => http.get<ArrearsPreview>(`/payroll/arrears/${id}`))) ?? null
}
async function raiseArrears() {
  const n = await notify.attempt(() => http.post<number>(`/payroll/arrears/${arrearsEmployee.value}`, { year: year.value, month: month.value }))
  if (n !== undefined) { notify.success('payroll.arrearsRaised', { count: n }); arrearsOpen.value = false; arrears.value = null; arrearsEmployee.value = null; load() }
}
const template = () => exportCsv('adjustments-template', ['EmployeeNumber', 'ComponentCode', 'Amount', 'Reason'].map(key => ({ key, label: key })), [{ EmployeeNumber: 'UAE-0001', ComponentCode: 'BONUS', Amount: 1500, Reason: 'Spot award' }])
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.adjustments')" :subtitle="$t('payroll.adjustmentsSubtitle')">
      <Select v-model="month" :options="months" option-label="label" option-value="value" class="w-36" @update:model-value="load" />
      <Select v-model="year" :options="years" class="w-28" @update:model-value="load" />
      <Button icon="pi pi-file" text v-tooltip="$t('employees.downloadTemplate')" @click="template" />
      <label class="p-button p-component p-button-outlined cursor-pointer"><i class="pi pi-upload me-2" />{{ $t('common.import') }}<input type="file" accept=".csv,.xlsx" class="hidden" @change="importFile" /></label>
      <Button :label="$t('payroll.arrears')" icon="pi pi-history" outlined @click="arrearsOpen = true" />
      <Button :label="$t('common.new')" icon="pi pi-plus" @click="dialog = { isRetro: false, months: 1 }" />
    </PageHeader>
    <Message v-if="importResult" :severity="importResult.errors.length ? 'warn' : 'success'" class="mb-4" @close="importResult = null">
      {{ $t('payroll.importedCount', { count: importResult.imported }) }}
      <ul v-if="importResult.errors.length" class="mt-1 list-disc ps-5 text-xs"><li v-for="(er, i) in importResult.errors.slice(0, 10)" :key="i">{{ er }}</li></ul>
    </Message>
    <div class="hcm-card">
      <DataTable :value="rows" size="small">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="employeeName" :header="$t('fields.employee')" />
        <Column field="componentCode" :header="$t('fields.componentCode')" />
        <Column :header="$t('fields.amount')"><template #body="{ data }"><span :class="data.amount < 0 ? 'text-red-600' : ''">{{ fmtMoney(data.amount) }}</span></template></Column>
        <Column field="reason" :header="$t('fields.reason')" />
        <Column :header="$t('fields.isRetro')"><template #body="{ data }"><span v-if="data.isRetro" class="text-xs">{{ fmtDate(data.retroFrom) }} – {{ fmtDate(data.retroTo) }}</span></template></Column>
        <Column><template #body="{ data }"><Tag v-if="data.processedInRunId" :value="$t('payroll.processed')" severity="success" /></template></Column>
        <Column body-class="text-end"><template #body="{ data }"><Button v-if="!data.processedInRunId" icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="remove(data)" /></template></Column>
      </DataTable>
    </div>
    <Dialog :visible="!!dialog" modal :header="$t('payroll.newAdjustment')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="v => !v && (dialog = null)">
      <DynamicForm v-if="dialog" :fields="fields" :model="dialog" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = null" /><Button :label="$t('common.save')" :disabled="!dialog?.employeeId || !dialog?.componentCode || !dialog?.amount || !dialog?.reason" @click="save" /></template>
    </Dialog>
    <Dialog v-model:visible="arrearsOpen" modal :header="$t('payroll.arrears')" :style="{ width: '44rem' }" :breakpoints="{ '640px': '96vw' }">
      <p class="mb-3 text-sm text-surface-500">{{ $t('payroll.arrearsHelp') }}</p>
      <EmployeePicker v-model="arrearsEmployee" class="mb-3 w-full" @update:model-value="previewArrears" />
      <template v-if="arrears">
        <DataTable :value="arrears.lines" size="small">
          <template #empty>{{ $t('payroll.noArrears') }}</template>
          <Column :header="$t('fields.period')"><template #body="{ data }">{{ monthName(data.month, data.year) }}</template></Column>
          <Column field="componentName" :header="$t('fields.componentCode')" />
          <Column :header="$t('payroll.paid')"><template #body="{ data }">{{ fmtMoney(data.paid, arrears!.currency) }}</template></Column>
          <Column :header="$t('payroll.due')"><template #body="{ data }">{{ fmtMoney(data.due, arrears!.currency) }}</template></Column>
          <Column :header="$t('payroll.difference')"><template #body="{ data }"><span class="font-semibold" :class="data.difference < 0 ? 'text-red-600' : ''">{{ fmtMoney(data.difference, arrears!.currency) }}</span></template></Column>
        </DataTable>
        <p v-if="arrears.lines.length" class="mt-3 text-end font-semibold">{{ $t('common.total') }}: {{ fmtMoney(arrears.total, arrears.currency) }}</p>
      </template>
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="arrearsOpen = false" />
        <Button :label="$t('payroll.payArrearsIn', { period: monthName(month, year) })" :disabled="!arrears?.lines.length" @click="raiseArrears" />
      </template>
    </Dialog>
  </div>
</template>
