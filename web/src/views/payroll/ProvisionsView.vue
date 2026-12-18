<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Select from 'primevue/select'
import Message from 'primevue/message'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import { useSession } from '@/stores/session'
import { resolveOptions } from '@/resources/options'
import { fmtMoney, monthName } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { P } from '@/utils/permissions'

interface Row { employeeId: string; employeeNumber: string; employeeName: string; department: string | null; currency: string; gratuityClosing: number; gratuityMovement: number; leaveClosing: number; leaveMovement: number; gratuityBasis: string | null; leaveBasis: string | null }
interface RunResult { employees: number; gratuityClosing: number; gratuityMovement: number; leaveClosing: number; leaveMovement: number; warnings: string[] }

const notify = useNotify()
const session = useSession()
const now = new Date()
const prev = new Date(now.getFullYear(), now.getMonth() - 1, 1)
const year = ref(prev.getFullYear())
const month = ref(prev.getMonth() + 1)
const years = Array.from({ length: 4 }, (_, i) => now.getFullYear() - i)
const months = Array.from({ length: 12 }, (_, i) => ({ label: monthName(i + 1), value: i + 1 }))
const companies = ref<{ value: string; label: string }[]>([])
const company = ref<string | null>(session.company)
const rows = ref<Row[]>([])
const result = ref<RunResult | null>(null)
const running = ref(false)
const canRun = computed(() => session.can(P.Payroll.Run))
const query = () => ({ legalEntityId: company.value!, year: year.value, month: month.value })
const currency = computed(() => rows.value[0]?.currency)
const total = (k: keyof Row) => rows.value.reduce((s, r) => s + (r[k] as number), 0)

async function load() {
  if (!company.value) return
  rows.value = (await notify.attempt(() => http.get<Row[]>('/payroll/provisions', query()))) ?? []
}
async function run() {
  running.value = true
  try {
    result.value = (await notify.attempt(() => http.post<RunResult>('/payroll/provisions/run', query()))) ?? null
    await load()
  } finally { running.value = false }
}
const download = (journal: boolean) => notify.attempt(() => http.download('/payroll/provisions/export', { query: { ...query(), journal } }))
onMounted(async () => {
  companies.value = (await resolveOptions('legalEntities')) as { value: string; label: string }[]
  company.value ??= companies.value[0]?.value ?? null
  load()
})
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.provisions')" :subtitle="$t('payroll.provisionsHint')">
      <Select v-model="company" :options="companies" option-label="label" option-value="value" class="w-56" @update:model-value="load" />
      <Select v-model="month" :options="months" option-label="label" option-value="value" class="w-36" @update:model-value="load" />
      <Select v-model="year" :options="years" class="w-28" @update:model-value="load" />
      <Button v-if="canRun" :label="$t('payroll.runProvisions')" icon="pi pi-calculator" :loading="running" :disabled="!company" @click="run" />
      <Button :label="$t('common.export')" icon="pi pi-download" outlined :disabled="!rows.length" @click="download(false)" />
      <Button :label="$t('payroll.journal')" icon="pi pi-book" outlined :disabled="!rows.length" @click="download(true)" />
    </PageHeader>
    <Message v-if="result" :severity="result.warnings.length ? 'warn' : 'success'" class="mb-4" @close="result = null">
      {{ $t('payroll.provisionsDone', { count: result.employees }) }}
      <ul v-if="result.warnings.length" class="mt-1 list-disc ps-5 text-xs"><li v-for="(w, i) in result.warnings.slice(0, 10)" :key="i">{{ w }}</li></ul>
    </Message>
    <div class="hcm-card">
      <DataTable :value="rows" size="small" paginator :rows="25">
        <template #empty>{{ $t('payroll.noProvisions') }}</template>
        <Column field="employeeNumber" :header="$t('fields.employeeNumber')" sortable />
        <Column field="employeeName" :header="$t('fields.employee')" sortable />
        <Column field="department" :header="$t('fields.departmentId')" />
        <Column :header="$t('payroll.gratuityLiability')" sortable field="gratuityClosing"><template #body="{ data }"><span v-tooltip="data.gratuityBasis">{{ fmtMoney(data.gratuityClosing, data.currency) }}</span></template></Column>
        <Column :header="$t('payroll.gratuityMovement')"><template #body="{ data }"><span :class="data.gratuityMovement < 0 ? 'text-red-600' : ''">{{ fmtMoney(data.gratuityMovement, data.currency) }}</span></template></Column>
        <Column :header="$t('payroll.leaveLiability')" sortable field="leaveClosing"><template #body="{ data }"><span v-tooltip="data.leaveBasis">{{ fmtMoney(data.leaveClosing, data.currency) }}</span></template></Column>
        <Column :header="$t('payroll.leaveMovement')"><template #body="{ data }"><span :class="data.leaveMovement < 0 ? 'text-red-600' : ''">{{ fmtMoney(data.leaveMovement, data.currency) }}</span></template></Column>
      </DataTable>
      <div v-if="rows.length" class="mt-3 flex flex-wrap justify-end gap-6 text-sm font-semibold">
        <span>{{ $t('payroll.gratuityLiability') }}: {{ fmtMoney(total('gratuityClosing'), currency) }} ({{ fmtMoney(total('gratuityMovement'), currency) }})</span>
        <span>{{ $t('payroll.leaveLiability') }}: {{ fmtMoney(total('leaveClosing'), currency) }} ({{ fmtMoney(total('leaveMovement'), currency) }})</span>
      </div>
    </div>
  </div>
</template>
