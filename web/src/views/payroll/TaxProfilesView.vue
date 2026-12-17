<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Select from 'primevue/select'
import SelectButton from 'primevue/selectbutton'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import MultiSelect from 'primevue/multiselect'
import Textarea from 'primevue/textarea'
import Dialog from 'primevue/dialog'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import StatusTag from '@/components/StatusTag.vue'
import TaxDeclarationFields from '@/components/TaxDeclarationFields.vue'
import { http } from '@/api/http'
import type { PagedResult, TaxProfile, TaxProfileRow } from '@/api/types'
import { enumLabel } from '@/resources/options'
import { fmtDate, fmtNumber } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

const { t } = useI18n()
const notify = useNotify()
const country = ref<'GB' | 'IN' | 'US'>('IN')
const status = ref<string | null>(null)
const search = ref('')
const rows = ref<TaxProfileRow[]>([])
const total = ref(0)
const page = ref(1)
const loading = ref(false)
const editing = ref<TaxProfile | null>(null)
const busy = ref(false)
const rejectNote = ref('')
const rejecting = ref(false)

const countries = computed(() => (['IN', 'GB', 'US'] as const).map(c => ({ value: c, label: t(`tax.countries.${c}`) })))
const statuses = computed(() => ['Draft', 'Submitted', 'Verified', 'Rejected'].map(v => ({ value: v, label: enumLabel('TaxDeclarationStatus', v) })))
const regimes = computed(() => ['New', 'Old'].map(v => ({ value: v, label: enumLabel('IndiaTaxRegime', v) })))
const filingStatuses = computed(() => ['Single', 'MarriedJointly', 'HeadOfHousehold'].map(v => ({ value: v, label: enumLabel('UsFilingStatus', v) })))
const loanPlans = [{ value: '1', label: 'Plan 1' }, { value: '2', label: 'Plan 2' }, { value: '4', label: 'Plan 4' }, { value: '5', label: 'Plan 5' }, { value: 'PG', label: 'PG' }]
const w4Fields = [['usDependentsCredit', 'dependentsCredit'], ['usOtherIncome', 'otherIncome'], ['usDeductions', 'deductions'], ['usExtraWithholding', 'extraWithholding']] as const

async function load() {
  loading.value = true
  const r = await notify.attempt(() => http.get<PagedResult<TaxProfileRow>>('/payroll/tax-profiles', { countryCode: country.value, status: status.value, search: search.value || null, page: page.value, pageSize: 50 }))
  loading.value = false
  if (r) { rows.value = r.items; total.value = r.total }
}
onMounted(load)
watch([country, status], () => { page.value = 1; load() })
let timer: ReturnType<typeof setTimeout> | undefined
watch(search, () => { clearTimeout(timer); timer = setTimeout(() => { page.value = 1; load() }, 300) })

async function open(row: TaxProfileRow) {
  editing.value = await notify.attempt(() => http.get<TaxProfile>(`/payroll/tax-profiles/${row.employeeId}`)) ?? null
  rejecting.value = false
  rejectNote.value = ''
}

async function save() {
  const p = editing.value!
  busy.value = true
  const ok = await notify.attempt(() => http.put(`/payroll/tax-profiles/${p.employeeId}`, {
    employeeId: p.employeeId, taxYear: p.taxYear, ukTaxCode: p.ukTaxCode || null, ukStudentLoanPlans: p.ukStudentLoanPlans,
    indiaRegime: p.indiaRegime, indiaDeclarations: p.indiaDeclarations, usFilingStatus: p.usFilingStatus,
    usDependentsCredit: p.usDependentsCredit ?? 0, usOtherIncome: p.usOtherIncome ?? 0, usDeductions: p.usDeductions ?? 0, usExtraWithholding: p.usExtraWithholding ?? 0
  }), 'tax.saved')
  busy.value = false
  if (ok !== undefined) { editing.value = null; load() }
}

async function review(verified: boolean) {
  const p = editing.value!
  const ok = await notify.attempt(() => http.post(`/payroll/tax-profiles/declarations/${p.id}/review`, { profileId: p.id, verified, note: verified ? null : rejectNote.value }), 'tax.reviewed')
  if (ok !== undefined) { editing.value = null; load() }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.taxProfiles')" />
    <div class="mb-4 flex flex-wrap items-center gap-2">
      <SelectButton v-model="country" :options="countries" option-label="label" option-value="value" :allow-empty="false" />
      <Select v-if="country === 'IN'" v-model="status" :options="statuses" option-label="label" option-value="value" show-clear :placeholder="$t('fields.status')" class="w-44" />
      <InputText v-model="search" :placeholder="$t('common.search')" class="w-full sm:w-64" />
    </div>
    <div class="hcm-card">
      <DataTable :value="rows" lazy paginator :rows="50" :total-records="total" :first="(page - 1) * 50" :loading="loading" size="small" row-hover class="cursor-pointer"
        @page="e => { page = e.page + 1; load() }" @row-click="e => open(e.data)">
        <template #empty><EmptyState icon="pi pi-percentage" /></template>
        <Column :header="$t('fields.employee')"><template #body="{ data }"><span class="font-medium">{{ data.employeeName }}</span> <span class="text-xs text-surface-500" dir="ltr">{{ data.employeeNumber }}</span></template></Column>
        <template v-if="country === 'GB'">
          <Column :header="$t('tax.ukTaxCode')"><template #body="{ data }"><span dir="ltr">{{ data.ukTaxCode ?? '1257L' }}</span><span v-if="!data.ukTaxCode" class="text-xs text-surface-400"> *</span></template></Column>
          <Column :header="$t('tax.studentLoans')"><template #body="{ data }"><span dir="ltr">{{ data.ukStudentLoanPlans ?? '—' }}</span></template></Column>
        </template>
        <template v-else-if="country === 'IN'">
          <Column :header="$t('tax.regime')"><template #body="{ data }">{{ enumLabel('IndiaTaxRegime', data.indiaRegime ?? 'New') }}</template></Column>
          <Column :header="$t('tax.declaredTotal')"><template #body="{ data }"><span dir="ltr">{{ data.declaredTotal ? fmtNumber(data.declaredTotal, 0) : '—' }}</span></template></Column>
          <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.declarationStatus ?? 'Draft'" enum-name="TaxDeclarationStatus" /></template></Column>
          <Column :header="$t('fields.submittedAt')"><template #body="{ data }">{{ fmtDate(data.submittedAt) }}</template></Column>
        </template>
        <template v-else>
          <Column :header="$t('tax.filingStatus')"><template #body="{ data }">{{ enumLabel('UsFilingStatus', data.usFilingStatus ?? 'Single') }}</template></Column>
        </template>
      </DataTable>
    </div>

    <Dialog :visible="!!editing" modal :header="editing ? $t('tax.edit', { name: editing.employeeName }) : ''" :style="{ width: '40rem' }" :breakpoints="{ '640px': '96vw' }"
      @update:visible="v => !v && (editing = null)">
      <template v-if="editing">
        <p class="mb-4 text-sm text-surface-500">{{ $t('tax.taxYear') }}: <span dir="ltr">{{ editing.taxYearLabel }}</span></p>
        <div v-if="editing.countryCode === 'GB'" class="space-y-4">
          <div><label class="mb-1 block text-sm font-medium" for="code">{{ $t('tax.ukTaxCode') }}</label>
            <InputText id="code" v-model="editing.ukTaxCode" placeholder="1257L" fluid dir="ltr" /><small class="text-surface-500">{{ $t('tax.ukTaxCodeHint') }}</small></div>
          <div><label class="mb-1 block text-sm font-medium" for="loans">{{ $t('tax.studentLoans') }}</label>
            <MultiSelect v-model="editing.ukStudentLoanPlans" input-id="loans" :options="loanPlans" option-label="label" option-value="value" display="chip" fluid /><small class="text-surface-500">{{ $t('tax.studentLoansHint') }}</small></div>
        </div>
        <div v-else-if="editing.countryCode === 'IN'" class="space-y-4">
          <div class="flex items-center justify-between"><SelectButton v-model="editing.indiaRegime" :options="regimes" option-label="label" option-value="value" :allow-empty="false" />
            <StatusTag :value="editing.declarationStatus" enum-name="TaxDeclarationStatus" /></div>
          <TaxDeclarationFields v-if="editing.indiaRegime === 'Old'" v-model="editing.indiaDeclarations" />
          <Message v-if="editing.reviewNote" severity="warn" :closable="false">{{ editing.reviewNote }}</Message>
          <div v-if="rejecting"><label class="mb-1 block text-sm font-medium" for="note">{{ $t('tax.rejectReason') }}</label><Textarea id="note" v-model="rejectNote" rows="2" fluid /></div>
        </div>
        <div v-else class="space-y-4">
          <div><label class="mb-1 block text-sm font-medium" for="fs">{{ $t('tax.filingStatus') }}</label>
            <Select v-model="editing.usFilingStatus" input-id="fs" :options="filingStatuses" option-label="label" option-value="value" fluid /></div>
          <div v-for="[f, label] in w4Fields" :key="f"><label class="mb-1 block text-sm font-medium" :for="f">{{ $t(`tax.${label}`) }}</label>
            <InputNumber v-model="editing[f]" :input-id="f" :min="0" :max-fraction-digits="2" fluid dir="ltr" /></div>
        </div>
      </template>
      <template #footer>
        <template v-if="editing?.countryCode === 'IN' && editing.declarationStatus === 'Submitted'">
          <Button v-if="!rejecting" :label="$t('tax.reject')" severity="danger" text @click="rejecting = true" />
          <Button v-else :label="$t('tax.reject')" severity="danger" :disabled="!rejectNote" @click="review(false)" />
          <Button :label="$t('tax.verify')" severity="success" icon="pi pi-check" @click="review(true)" />
        </template>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="editing = null" />
        <Button :label="$t('common.save')" icon="pi pi-check" :loading="busy" @click="save" />
      </template>
    </Dialog>
  </div>
</template>
