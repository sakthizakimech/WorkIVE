<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Select from 'primevue/select'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import { useSession } from '@/stores/session'
import { resolveOptions } from '@/resources/options'
import { fmtMoney, fmtNumber, monthName } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Row { assignmentId: string; employeeNumber: string; employeeName: string; homeLegalEntityName: string; hostLegalEntityName: string; kind: string; fte: number; rechargePercent: number; assignedDays: number; daysInPeriod: number; currency: string; homeCost: number; recharge: number; note: string | null }

const notify = useNotify()
const session = useSession()
const now = new Date()
const prev = new Date(now.getFullYear(), now.getMonth() - 1, 1)
const year = ref(prev.getFullYear())
const month = ref(prev.getMonth() + 1)
const years = Array.from({ length: 4 }, (_, i) => now.getFullYear() - i)
const months = Array.from({ length: 12 }, (_, i) => ({ label: monthName(i + 1), value: i + 1 }))
const companies = ref<{ value: string | null; label: string }[]>([])
const company = ref<string | null>(session.company)
const rows = ref<Row[]>([])
const query = () => ({ year: year.value, month: month.value, ...(company.value ? { legalEntityId: company.value } : {}) })

async function load() {
  rows.value = (await notify.attempt(() => http.get<Row[]>('/payroll/recharges', query()))) ?? []
}
const download = () => notify.attempt(() => http.download('/payroll/recharges/export', { query: query() }))
onMounted(async () => {
  companies.value = [{ value: null, label: '—' }, ...((await resolveOptions('legalEntities')) as { value: string; label: string }[])]
  load()
})
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.recharges')" :subtitle="$t('payroll.rechargesHint')">
      <Select v-model="company" :options="companies" option-label="label" option-value="value" class="w-56" :placeholder="$t('payroll.allCompanies')" @update:model-value="load" />
      <Select v-model="month" :options="months" option-label="label" option-value="value" class="w-36" @update:model-value="load" />
      <Select v-model="year" :options="years" class="w-28" @update:model-value="load" />
      <Button :label="$t('common.export')" icon="pi pi-download" outlined :disabled="!rows.length" @click="download" />
    </PageHeader>
    <div class="hcm-card">
      <DataTable :value="rows" size="small" paginator :rows="25" row-group-mode="subheader" group-rows-by="homeLegalEntityName">
        <template #empty>{{ $t('payroll.noRecharges') }}</template>
        <template #groupheader="{ data }"><span class="font-semibold">{{ data.homeLegalEntityName }}</span></template>
        <Column field="employeeNumber" :header="$t('fields.employeeNumber')" />
        <Column field="employeeName" :header="$t('fields.employee')" />
        <Column field="hostLegalEntityName" :header="$t('fields.hostLegalEntityId')" />
        <Column :header="$t('fields.kind')"><template #body="{ data }">{{ $t(`enums.AssignmentKind.${data.kind}`) }}</template></Column>
        <Column :header="$t('fields.rechargePercent')"><template #body="{ data }">{{ fmtNumber(data.rechargePercent) }}%</template></Column>
        <Column :header="$t('payroll.assignedDays')"><template #body="{ data }">{{ data.assignedDays }} / {{ data.daysInPeriod }}</template></Column>
        <Column :header="$t('payroll.homeCost')"><template #body="{ data }">{{ fmtMoney(data.homeCost, data.currency) }}</template></Column>
        <Column :header="$t('payroll.recharge')"><template #body="{ data }"><span v-tooltip="data.note" class="font-semibold">{{ fmtMoney(data.recharge, data.currency) }}</span><i v-if="data.note" class="pi pi-exclamation-triangle ms-1 text-amber-500" /></template></Column>
      </DataTable>
    </div>
  </div>
</template>
