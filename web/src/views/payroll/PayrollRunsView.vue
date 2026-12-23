<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import FieldInput from '@/components/FieldInput.vue'
import { http } from '@/api/http'
import type { PayrollRun } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtMoney, monthName } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

const router = useRouter()
const notify = useNotify()
const session = useSession()
const runs = ref<PayrollRun[]>([])
const year = ref<number | null>(new Date().getFullYear())
const legalEntityId = ref<string | null>(session.company)
const status = ref<string | null>(null)
const years = Array.from({ length: 5 }, (_, i) => new Date().getFullYear() - i)
const loading = ref(false)
async function load() {
  loading.value = true
  runs.value = (await notify.attempt(() => http.get<PayrollRun[]>('/payroll/runs', { year: year.value, legalEntityId: legalEntityId.value, status: status.value }))) ?? []
  loading.value = false
}
onMounted(load)
const dialog = ref(false)
const model = ref<Model>({})
const fields: FieldDef[] = [
  { key: 'legalEntityId', type: 'select', options: 'legalEntities', required: true, span: 2 }, { key: 'year', type: 'number', required: true }, { key: 'month', type: 'number', min: 1, max: 12, required: true },
  { key: 'runType', type: 'select', options: 'enum:PayrollRunType', required: true }, { key: 'payDate', type: 'date', hint: 'hints.payDate' },
  { key: 'periodStart', type: 'date', showWhen: m => m.runType !== 'Regular' }, { key: 'periodEnd', type: 'date', showWhen: m => m.runType !== 'Regular' }, { key: 'notes', type: 'textarea', span: 2 }
]
function open() { const d = new Date(); model.value = { year: d.getFullYear(), month: d.getMonth() + 1, runType: 'Regular', legalEntityId: legalEntityId.value }; dialog.value = true }
async function create() {
  const id = await notify.attempt(() => http.post<string>('/payroll/runs', model.value), 'payroll.runCreated')
  if (id) router.push(`/payroll/runs/${id}`)
}
const leField: FieldDef = { key: 'legalEntityId', type: 'select', options: 'legalEntities' }
const stField: FieldDef = { key: 'status', type: 'select', options: 'enum:PayrollRunStatus' }
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.payrollRuns')">
      <FieldInput v-model="legalEntityId" :field="leField" class="!w-52" @update:model-value="load" />
      <FieldInput v-model="status" :field="stField" class="!w-40" @update:model-value="load" />
      <Select v-model="year" :options="years" show-clear class="w-28" @update:model-value="load" />
      <Button v-if="session.can(P.Payroll.Run)" :label="$t('payroll.newRun')" icon="pi pi-plus" @click="open" />
    </PageHeader>
    <div class="hcm-card">
      <DataTable :value="runs" :loading="loading" size="small" row-hover class="cursor-pointer" @row-click="e => router.push(`/payroll/runs/${e.data.id}`)">
        <template #empty>{{ $t('payroll.noRuns') }}</template>
        <Column :header="$t('fields.period')"><template #body="{ data }"><span class="font-medium">{{ monthName(data.month, data.year) }}</span></template></Column>
        <Column field="legalEntityName" :header="$t('fields.legalEntityId')" />
        <Column :header="$t('fields.runType')"><template #body="{ data }">{{ $t(`enums.PayrollRunType.${data.runType}`) }}</template></Column>
        <Column :header="$t('fields.payDate')"><template #body="{ data }">{{ fmtDate(data.payDate) }}</template></Column>
        <Column field="employeeCount" :header="$t('fields.employees')" />
        <Column :header="$t('payroll.gross')"><template #body="{ data }">{{ fmtMoney(data.totalGross, data.currency) }}</template></Column>
        <Column :header="$t('payroll.net')"><template #body="{ data }"><span class="font-semibold">{{ fmtMoney(data.totalNet, data.currency) }}</span></template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.runStatus" enum-name="PayrollRunStatus" /></template></Column>
      </DataTable>
    </div>
    <Dialog v-model:visible="dialog" modal :header="$t('payroll.newRun')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }">
      <DynamicForm :fields="fields" :model="model" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = false" /><Button :label="$t('common.create')" :disabled="!model.legalEntityId || !model.year || !model.month" @click="create" /></template>
    </Dialog>
  </div>
</template>
