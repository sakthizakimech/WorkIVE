<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Select from 'primevue/select'
import Button from 'primevue/button'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import { http } from '@/api/http'
import { fmtDate, fmtMoney, monthName } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface MyPayslip { id: string; year: number; month: number; payDate: string; currency: string; grossEarnings: number; totalDeductions: number; netPay: number }
interface YearEnd { taxYear: number; taxYearLabel: string; kind: string; title: string; periods: number; yearComplete: boolean }
interface Loan { id: string; loanType: string; principal: number; currency: string; installmentAmount: number; outstanding: number; loanStatus: string }
const notify = useNotify()
const year = ref<number | null>(null)
const slips = ref<MyPayslip[]>([])
const loans = ref<Loan[]>([])
const yearEnd = ref<YearEnd[]>([])
const years = computed(() => Array.from({ length: 5 }, (_, i) => new Date().getFullYear() - i).map(y => ({ label: String(y), value: y })))
async function load() {
  try { slips.value = await http.get<MyPayslip[]>('/me/payslips', { year: year.value }) } catch (e) { notify.error(e) }
}
onMounted(async () => {
  load()
  http.get<YearEnd[]>('/me/year-end').then(r => (yearEnd.value = r ?? [])).catch(() => (yearEnd.value = []))
  try { loans.value = await http.get<Loan[]>('/me/loans') } catch { loans.value = [] }
})
const latest = computed(() => slips.value[0])
const downloadYearEnd = (y: YearEnd) => notify.attempt(() => http.download(`/me/year-end/${y.taxYear}/pdf`))
const download = (s: MyPayslip) => notify.attempt(() => http.download(`/payroll/payslips/${s.id}/pdf`))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myPayslips')">
      <Select v-model="year" :options="years" option-label="label" option-value="value" show-clear :placeholder="$t('common.allYears')" class="w-40" @update:model-value="load" />
    </PageHeader>
    <div v-if="latest" class="mb-5 grid gap-4 sm:grid-cols-3">
      <div class="hcm-card bg-gradient-to-br from-primary-600 to-primary-500 !text-white sm:col-span-1">
        <p class="text-sm opacity-80">{{ $t('payroll.latestNet') }} · {{ monthName(latest.month, latest.year) }}</p>
        <p class="mt-2 text-3xl font-semibold">{{ fmtMoney(latest.netPay, latest.currency) }}</p>
        <p class="mt-1 text-sm opacity-80">{{ $t('payroll.paidOn', { date: fmtDate(latest.payDate) }) }}</p>
      </div>
      <div class="hcm-card"><p class="text-sm text-surface-500">{{ $t('payroll.gross') }}</p><p class="mt-2 text-2xl font-semibold">{{ fmtMoney(latest.grossEarnings, latest.currency) }}</p></div>
      <div class="hcm-card"><p class="text-sm text-surface-500">{{ $t('payroll.deductions') }}</p><p class="mt-2 text-2xl font-semibold">{{ fmtMoney(latest.totalDeductions, latest.currency) }}</p></div>
    </div>
    <div class="hcm-card">
      <DataTable :value="slips" size="small" row-hover class="cursor-pointer" @row-click="e => $router.push(`/me/payslips/${e.data.id}`)">
        <template #empty><EmptyState icon="pi pi-wallet" :title="$t('payroll.noPayslips')" /></template>
        <Column :header="$t('fields.period')"><template #body="{ data }">{{ monthName(data.month, data.year) }}</template></Column>
        <Column :header="$t('fields.payDate')"><template #body="{ data }">{{ fmtDate(data.payDate) }}</template></Column>
        <Column :header="$t('payroll.gross')"><template #body="{ data }">{{ fmtMoney(data.grossEarnings, data.currency) }}</template></Column>
        <Column :header="$t('payroll.deductions')"><template #body="{ data }">{{ fmtMoney(data.totalDeductions, data.currency) }}</template></Column>
        <Column :header="$t('payroll.net')"><template #body="{ data }"><span class="font-semibold">{{ fmtMoney(data.netPay, data.currency) }}</span></template></Column>
        <Column body-class="text-end"><template #body="{ data }"><Button icon="pi pi-file-pdf" text rounded :aria-label="$t('common.download')" @click.stop="download(data)" /></template></Column>
      </DataTable>
    </div>
    <div v-if="yearEnd.length" class="hcm-card mt-4">
      <h3 class="mb-3 font-semibold">{{ $t('yearEnd.mine') }}</h3>
      <ul class="divide-y divide-surface-100 dark:divide-surface-800">
        <li v-for="y in yearEnd" :key="`${y.kind}-${y.taxYear}`" class="flex items-center justify-between gap-3 py-2">
          <div>
            <p class="font-medium">{{ y.title }} · {{ y.taxYearLabel }}</p>
            <p class="text-sm text-surface-500">{{ $t('yearEnd.periodsCount', { n: y.periods }) }}<span v-if="!y.yearComplete"> · {{ $t('yearEnd.inProgress') }}</span></p>
          </div>
          <Button icon="pi pi-file-pdf" :label="$t('common.download')" text @click="downloadYearEnd(y)" />
        </li>
      </ul>
    </div>
    <div v-if="loans.length" class="hcm-card mt-4">
      <h3 class="mb-3 font-semibold">{{ $t('payroll.myLoans') }}</h3>
      <DataTable :value="loans" size="small">
        <Column field="loanType" :header="$t('fields.loanType')" />
        <Column :header="$t('fields.principal')"><template #body="{ data }">{{ fmtMoney(data.principal, data.currency) }}</template></Column>
        <Column :header="$t('fields.installmentAmount')"><template #body="{ data }">{{ fmtMoney(data.installmentAmount, data.currency) }}</template></Column>
        <Column :header="$t('fields.outstanding')"><template #body="{ data }">{{ fmtMoney(data.outstanding, data.currency) }}</template></Column>
        <Column field="loanStatus" :header="$t('fields.status')" />
      </DataTable>
    </div>
  </div>
</template>
