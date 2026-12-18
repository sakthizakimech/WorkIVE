<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { PagedResult, PayrollRun } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtMoney, fmtNumber, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

/** Final settlements: employees serving notice, their end-of-service estimate, and FinalSettlement payroll runs. */
const router = useRouter()
const notify = useNotify()
const leavers = ref<Model[]>([])
const runs = ref<PayrollRun[]>([])
async function load() {
  const [l, r] = await Promise.all([
    http.get<PagedResult<Model>>('/employees', { status: 'OnNotice', pageSize: 200 }).catch(() => ({ items: [] as Model[] })),
    http.get<PayrollRun[]>('/payroll/runs').catch(() => [] as PayrollRun[])
  ])
  leavers.value = l.items; runs.value = r.filter(x => x.runType === 'FinalSettlement')
}
onMounted(load)
const estimateFor = ref<Model | null>(null)
const estimate = ref<Model | null>(null)
async function openEstimate(emp: Model) {
  estimateFor.value = emp; estimate.value = null
  const detail = await http.get<Model>(`/employees/${emp.id}`)
  estimate.value = (await notify.attempt(() => http.get<Model>(`/employees/${emp.id}/end-of-service`, { asOf: detail.lastWorkingDate ?? isoDate(new Date()), terminationType: detail.terminationType && detail.terminationType !== 'None' ? detail.terminationType : 'Resignation' }))) ?? null
}
const creating = ref<string | null>(null)
// Gratuity paid before leaving: added to the chosen month's payroll and deducted from the final award.
const advance = ref<Model | null>(null)
const advanceFields: FieldDef[] = [
  { key: 'employeeId', type: 'employee', required: true, span: 2 }, { key: 'amount', type: 'decimal', min: 0, required: true },
  { key: 'month', type: 'number', min: 1, max: 12, required: true }, { key: 'year', type: 'number', min: 2000, max: 2100, required: true }, { key: 'reason', required: true, span: 2 }
]
async function payAdvance() {
  const r = await notify.attempt(() => http.post<{ remaining: number }>('/payroll/gratuity-advances', advance.value))
  if (r) { notify.success('payroll.gratuityAdvancePaid', { remaining: fmtMoney(r.remaining) }); advance.value = null }
}
async function createSettlement(emp: Model) {
  if (!(await notify.ask('payroll.confirmSettlement'))) return
  creating.value = emp.id
  try {
    const detail = await http.get<Model>(`/employees/${emp.id}`)
    const lwd = new Date((detail.lastWorkingDate ?? isoDate(new Date())) + 'T00:00:00')
    const runId = await http.post<string>('/payroll/runs', {
      legalEntityId: detail.legalEntityId, year: lwd.getFullYear(), month: lwd.getMonth() + 1, runType: 'FinalSettlement',
      periodStart: isoDate(new Date(lwd.getFullYear(), lwd.getMonth(), 1)), periodEnd: isoDate(lwd), payDate: null, notes: `Final settlement — ${emp.displayName}`
    })
    await http.post(`/payroll/runs/${runId}/calculate`, { runId, employeeIds: [emp.id] })
    notify.success('payroll.settlementCreated')
    router.push(`/payroll/runs/${runId}`)
  } catch (e) { notify.error(e) } finally { creating.value = null }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.settlements')" :subtitle="$t('payroll.settlementsSubtitle')">
      <Button :label="$t('payroll.gratuityAdvance')" icon="pi pi-money-bill" outlined @click="advance = { year: new Date().getFullYear(), month: new Date().getMonth() + 1 }" />
    </PageHeader>
    <div class="hcm-card mb-4">
      <h3 class="mb-3 font-semibold">{{ $t('payroll.servingNotice') }}</h3>
      <DataTable :value="leavers" size="small">
        <template #empty>{{ $t('payroll.noLeavers') }}</template>
        <Column :header="$t('fields.employee')"><template #body="{ data }"><RouterLink :to="`/employees/${data.id}?tab=eos`" class="font-medium hover:text-primary-600">{{ data.displayName }}</RouterLink><span class="block text-xs text-surface-500">{{ data.employeeNumber }}</span></template></Column>
        <Column field="departmentName" :header="$t('fields.departmentId')" />
        <Column field="legalEntityName" :header="$t('fields.legalEntityId')" />
        <Column :header="$t('fields.hireDate')"><template #body="{ data }">{{ fmtDate(data.hireDate) }}</template></Column>
        <Column body-class="text-end whitespace-nowrap">
          <template #body="{ data }">
            <Button :label="$t('payroll.estimate')" icon="pi pi-calculator" text size="small" @click="openEstimate(data)" />
            <Button :label="$t('payroll.createSettlement')" icon="pi pi-wallet" size="small" :loading="creating === data.id" @click="createSettlement(data)" />
          </template>
        </Column>
      </DataTable>
    </div>
    <div class="hcm-card">
      <h3 class="mb-3 font-semibold">{{ $t('payroll.settlementRuns') }}</h3>
      <DataTable :value="runs" size="small" row-hover class="cursor-pointer" @row-click="e => router.push(`/payroll/runs/${e.data.id}`)">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="notes" :header="$t('fields.description')" />
        <Column :header="$t('fields.periodEnd')"><template #body="{ data }">{{ fmtDate(data.periodEnd) }}</template></Column>
        <Column :header="$t('payroll.net')"><template #body="{ data }">{{ fmtMoney(data.totalNet, data.currency) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.runStatus" enum-name="PayrollRunStatus" /></template></Column>
      </DataTable>
    </div>
    <Dialog :visible="!!estimateFor" modal :header="`${$t('employees.eosEstimate')} — ${estimateFor?.displayName}`" :style="{ width: '32rem' }" @update:visible="v => !v && (estimateFor = null)">
      <div v-if="estimate" class="space-y-2 text-sm">
        <div class="flex justify-between"><span>{{ $t('employees.serviceYears') }}</span><span>{{ fmtNumber(estimate.serviceYears, 2) }}</span></div>
        <div class="flex justify-between"><span>{{ $t('employees.gratuity') }}</span><span>{{ fmtMoney(estimate.amount, estimate.currency) }}</span></div>
        <div class="flex justify-between"><span>{{ $t('employees.leaveEncashment', { days: fmtNumber(estimate.leaveEncashmentDays, 1) }) }}</span><span>{{ fmtMoney(estimate.leaveEncashmentAmount, estimate.currency) }}</span></div>
        <div class="flex justify-between border-t border-surface-200 pt-2 font-semibold dark:border-surface-700"><span>{{ $t('common.total') }}</span><span>{{ fmtMoney(estimate.total, estimate.currency) }}</span></div>
        <pre class="whitespace-pre-wrap rounded bg-surface-50 p-3 text-xs dark:bg-surface-800">{{ estimate.breakdown }}</pre>
      </div>
      <p v-else class="text-sm text-surface-500">{{ $t('common.loading') }}</p>
    </Dialog>
    <Dialog :visible="!!advance" modal :header="$t('payroll.gratuityAdvance')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="v => !v && (advance = null)">
      <p class="mb-3 text-sm text-surface-500">{{ $t('payroll.gratuityAdvanceHelp') }}</p>
      <DynamicForm v-if="advance" :fields="advanceFields" :model="advance" />
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="advance = null" />
        <Button :label="$t('common.save')" :disabled="!advance?.employeeId || !advance?.amount || !advance?.reason" @click="payAdvance" />
      </template>
    </Dialog>
  </div>
</template>
