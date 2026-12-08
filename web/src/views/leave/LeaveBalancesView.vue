<script setup lang="ts">
import { ref, watch } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import EmployeePicker from '@/components/EmployeePicker.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { LeaveBalance } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtNumber } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

const notify = useNotify()
const session = useSession()
const employeeId = ref<string | null>(null)
const year = ref(new Date().getFullYear())
const years = Array.from({ length: 4 }, (_, i) => new Date().getFullYear() + 1 - i)
const balances = ref<LeaveBalance[]>([])
const ledgerFor = ref<LeaveBalance | null>(null)
const ledger = ref<Model[]>([])
async function load() {
  if (!employeeId.value) { balances.value = []; return }
  balances.value = (await notify.attempt(() => http.get<LeaveBalance[]>('/leave/balances', { employeeId: employeeId.value, year: year.value }))) ?? []
}
watch([employeeId, year], load)
async function openLedger(b: LeaveBalance) {
  ledgerFor.value = b
  ledger.value = (await notify.attempt(() => http.get<Model[]>('/leave/ledger', { employeeId: employeeId.value, leaveTypeId: b.leaveTypeId, year: year.value }))) ?? []
}

const adjust = ref<Model | null>(null)
const adjustFields: FieldDef[] = [
  { key: 'leaveTypeId', type: 'select', options: 'leaveTypes', required: true, span: 2 },
  { key: 'entryType', type: 'select', options: [{ label: 'Adjustment', value: 'Adjustment' }, { label: 'Opening', value: 'Opening' }, { label: 'CarryForward', value: 'CarryForward' }].map(o => ({ ...o, label: `enums.LeaveLedgerEntryType.${o.value}` })), required: true },
  { key: 'amount', type: 'decimal', required: true, hint: 'leave.adjustHint' }, { key: 'expiresOn', type: 'date' }, { key: 'notes', type: 'textarea', required: true, span: 2 }
]
async function saveAdjust() {
  const ok = await notify.attempt(() => http.post('/leave/balances/adjust', { ...adjust.value, employeeId: employeeId.value, year: year.value }), 'leave.balanceAdjusted')
  if (ok !== undefined) { adjust.value = null; load() }
}
const encash = ref<Model | null>(null)
const encashFields: FieldDef[] = [
  { key: 'leaveTypeId', type: 'select', options: 'leaveTypes', required: true, span: 2 }, { key: 'days', type: 'decimal', required: true, span: 2 },
  { key: 'payYear', type: 'number', required: true }, { key: 'payMonth', type: 'number', min: 1, max: 12, required: true }
]
async function saveEncash() {
  const amount = await notify.attempt(() => http.post<number>('/leave/encashments', { ...encash.value, employeeId: employeeId.value }))
  if (amount !== undefined) { notify.success('leave.encashed', { amount: fmtNumber(Number(amount)) }); encash.value = null; load() }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.leaveBalances')">
      <EmployeePicker v-model="employeeId" class="w-72" />
      <Select v-model="year" :options="years" class="w-28" />
      <template v-if="employeeId && session.can(P.Leave.BalanceAdjust)">
        <Button :label="$t('leave.adjust')" icon="pi pi-sliders-h" outlined @click="adjust = { entryType: 'Adjustment' }" />
        <Button :label="$t('leave.encash')" icon="pi pi-money-bill" outlined @click="encash = { payYear: new Date().getFullYear(), payMonth: new Date().getMonth() + 1 }" />
      </template>
    </PageHeader>
    <EmptyState v-if="!employeeId" icon="pi pi-user" :title="$t('leave.pickEmployee')" />
    <div v-else class="hcm-card">
      <DataTable :value="balances" size="small" row-hover class="cursor-pointer" @row-click="e => openLedger(e.data)">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column :header="$t('fields.leaveType')"><template #body="{ data }"><span class="inline-flex items-center gap-2"><span class="h-2.5 w-2.5 rounded-full" :style="{ background: data.color }" />{{ data.name }}</span></template></Column>
        <Column v-for="k in ['entitlement', 'opening', 'accrued', 'adjusted', 'taken', 'pending']" :key="k" :header="$t(`leave.${k}`)"><template #body="{ data }">{{ data.isBalanceTracked ? fmtNumber(data[k], 1) : '—' }}</template></Column>
        <Column :header="$t('leave.available')"><template #body="{ data }"><span class="font-semibold">{{ data.isBalanceTracked ? fmtNumber(data.available, 1) : '∞' }}</span></template></Column>
      </DataTable>
    </div>
    <Dialog :visible="!!ledgerFor" modal :header="$t('leave.ledgerFor', { type: ledgerFor?.name })" :style="{ width: '40rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="v => !v && (ledgerFor = null)">
      <DataTable :value="ledger" size="small">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column :header="$t('fields.date')"><template #body="{ data }">{{ fmtDate(data.entryDate) }}</template></Column>
        <Column :header="$t('fields.type')"><template #body="{ data }">{{ $t(`enums.LeaveLedgerEntryType.${data.entryType}`) }}</template></Column>
        <Column :header="$t('fields.amount')"><template #body="{ data }"><span :class="data.amount < 0 ? 'text-red-600' : 'text-green-600'">{{ data.amount > 0 ? '+' : '' }}{{ fmtNumber(data.amount, 2) }}</span></template></Column>
        <Column field="notes" :header="$t('fields.notes')" />
      </DataTable>
    </Dialog>
    <Dialog :visible="!!adjust" modal :header="$t('leave.adjust')" :style="{ width: '32rem' }" @update:visible="v => !v && (adjust = null)">
      <DynamicForm v-if="adjust" :fields="adjustFields" :model="adjust" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="adjust = null" /><Button :label="$t('common.save')" :disabled="!adjust?.leaveTypeId || !adjust?.amount || !adjust?.notes" @click="saveAdjust" /></template>
    </Dialog>
    <Dialog :visible="!!encash" modal :header="$t('leave.encash')" :style="{ width: '30rem' }" @update:visible="v => !v && (encash = null)">
      <DynamicForm v-if="encash" :fields="encashFields" :model="encash" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="encash = null" /><Button :label="$t('common.save')" :disabled="!encash?.leaveTypeId || !encash?.days" @click="saveEncash" /></template>
    </Dialog>
  </div>
</template>
