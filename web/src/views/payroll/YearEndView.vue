<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import Button from 'primevue/button'
import Select from 'primevue/select'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import { http } from '@/api/http'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'
import { fmtDate, fmtMoney } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Entity { id: string; code: string; name: string; countryCode: string }
interface Row { employeeId: string; employeeNumber: string; employeeName: string; periods: number; currency: string; gross: number; tax: number; net: number }
interface YearEnd { kind: string; title: string; taxYear: number; taxYearLabel: string; from: string; to: string; rows: Row[] }

const notify = useNotify()
const session = useSession()
const entities = ref<Entity[]>([])
const entityId = ref<string | null>(null)
const taxYear = ref(new Date().getFullYear() - 1)
const data = ref<YearEnd | null>(null)
const loading = ref(false)
const years = computed(() => Array.from({ length: 6 }, (_, i) => new Date().getFullYear() - i).map(y => ({ value: y, label: String(y) })))

async function load() {
  if (!entityId.value) return
  loading.value = true
  data.value = (await notify.attempt(() => http.get<YearEnd>('/payroll/year-end', { legalEntityId: entityId.value, taxYear: taxYear.value }))) ?? null
  loading.value = false
}
onMounted(async () => {
  entities.value = (await notify.attempt(() => http.get<Entity[]>('/organization/legal-entities'))) ?? []
  entityId.value = entities.value.find(e => e.id === session.company)?.id ?? entities.value[0]?.id ?? null
})
watch([entityId, taxYear], load)
const summary = () => notify.attempt(() => http.download('/payroll/year-end/summary', { query: { legalEntityId: entityId.value!, taxYear: String(taxYear.value) } }))
const pdf = (r: Row) => notify.attempt(() => http.download(`/payroll/year-end/${r.employeeId}/${taxYear.value}/pdf`, { query: { legalEntityId: entityId.value! } }))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.yearEnd')" :subtitle="data ? `${data.title} · ${data.taxYearLabel} (${fmtDate(data.from)} – ${fmtDate(data.to)})` : $t('yearEnd.subtitle')">
      <Select v-model="entityId" :options="entities" option-value="id" :option-label="(e: Entity) => `${e.code} · ${e.name}`" class="w-64" :aria-label="$t('fields.legalEntityId')" />
      <Select v-model="taxYear" :options="years" option-value="value" option-label="label" class="w-32" :aria-label="$t('yearEnd.taxYear')" />
      <Button v-if="session.can(P.Payroll.Export)" :label="$t('yearEnd.summary')" icon="pi pi-file-excel" outlined :disabled="!data?.rows.length" @click="summary" />
    </PageHeader>
    <div class="hcm-card">
      <DataTable :value="data?.rows ?? []" :loading="loading" size="small" paginator :rows="50">
        <template #empty><EmptyState icon="pi pi-calendar" :title="$t('yearEnd.empty')" /></template>
        <Column field="employeeNumber" :header="$t('fields.employeeNumber')" />
        <Column field="employeeName" :header="$t('fields.employee')" />
        <Column field="periods" :header="$t('yearEnd.periods')" />
        <Column :header="$t('payroll.gross')"><template #body="{ data: r }">{{ fmtMoney(r.gross, r.currency) }}</template></Column>
        <Column :header="$t('yearEnd.tax')"><template #body="{ data: r }">{{ fmtMoney(r.tax, r.currency) }}</template></Column>
        <Column :header="$t('payroll.net')"><template #body="{ data: r }">{{ fmtMoney(r.net, r.currency) }}</template></Column>
        <Column body-class="text-end"><template #body="{ data: r }"><Button icon="pi pi-file-pdf" text rounded :aria-label="$t('common.download')" @click="pdf(r)" /></template></Column>
      </DataTable>
    </div>
  </div>
</template>
