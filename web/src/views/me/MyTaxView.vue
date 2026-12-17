<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Select from 'primevue/select'
import SelectButton from 'primevue/selectbutton'
import InputNumber from 'primevue/inputnumber'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import StatusTag from '@/components/StatusTag.vue'
import TaxDeclarationFields from '@/components/TaxDeclarationFields.vue'
import { http } from '@/api/http'
import { enumLabel } from '@/resources/options'
import { fmtDate, fmtNumber } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import type { TaxProfile } from '@/api/types'

const notify = useNotify()
const profile = ref<TaxProfile | null>(null)
const year = ref<number | null>(null)
const busy = ref(false)

const regimes = computed(() => ['New', 'Old'].map(v => ({ value: v, label: enumLabel('IndiaTaxRegime', v) })))
const filingStatuses = computed(() => ['Single', 'MarriedJointly', 'HeadOfHousehold'].map(v => ({ value: v, label: enumLabel('UsFilingStatus', v) })))
const years = computed(() => {
  if (!profile.value) return []
  const current = new Date().getFullYear()
  return [current - 1, current, current + 1].map(y => ({ value: y, label: profile.value!.taxYearLabel.includes('-') ? `${y}-${String((y + 1) % 100).padStart(2, '0')}` : String(y) }))
})

async function load() {
  profile.value = await http.get<TaxProfile>('/me/tax-profile', { taxYear: year.value })
  year.value = profile.value.taxYear
}
onMounted(load)

async function save(submit: boolean) {
  const p = profile.value!
  busy.value = true
  const ok = await notify.attempt(() => http.put('/me/tax-profile', {
    taxYear: p.taxYear, indiaRegime: p.indiaRegime, indiaDeclarations: p.indiaDeclarations,
    usFilingStatus: p.usFilingStatus, usDependentsCredit: p.usDependentsCredit ?? 0, usOtherIncome: p.usOtherIncome ?? 0,
    usDeductions: p.usDeductions ?? 0, usExtraWithholding: p.usExtraWithholding ?? 0, submit
  }), submit ? 'tax.submitted' : 'tax.saved')
  busy.value = false
  if (ok !== undefined) load()
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myTax')" :subtitle="$t('tax.subtitle')">
      <Select v-if="profile && ['GB', 'IN', 'US'].includes(profile.countryCode)" v-model="year" :options="years" option-label="label" option-value="value"
        :aria-label="$t('tax.taxYear')" class="w-36" @change="load" />
    </PageHeader>

    <template v-if="profile">
      <EmptyState v-if="!['GB', 'IN', 'US'].includes(profile.countryCode)" icon="pi pi-percentage" :title="$t('tax.notApplicable')" />

      <!-- India: regime and investment declaration -->
      <div v-else-if="profile.countryCode === 'IN'" class="grid gap-4 xl:grid-cols-3">
        <div class="hcm-card xl:col-span-2">
          <div class="mb-4 flex flex-wrap items-center justify-between gap-2">
            <h3 class="font-semibold">{{ $t('tax.regime') }} · {{ profile.taxYearLabel }}</h3>
            <StatusTag :value="profile.declarationStatus" enum-name="TaxDeclarationStatus" />
          </div>
          <SelectButton v-model="profile.indiaRegime" :options="regimes" option-label="label" option-value="value" :allow-empty="false" />
          <p class="mt-2 text-sm text-surface-500">{{ $t('tax.regimeHint') }}</p>

          <template v-if="profile.indiaRegime === 'Old'">
            <h3 class="mb-1 mt-6 font-semibold">{{ $t('tax.declarations') }}</h3>
            <p class="mb-4 text-sm text-surface-500">{{ $t('tax.declarationHint') }}</p>
            <TaxDeclarationFields v-model="profile.indiaDeclarations" />
          </template>

          <Message v-if="profile.declarationStatus === 'Verified'" severity="success" :closable="false" class="mt-4">{{ $t('tax.verifiedNote') }}</Message>
          <Message v-if="profile.declarationStatus === 'Rejected'" severity="warn" :closable="false" class="mt-4">{{ $t('tax.rejectedNote', { note: profile.reviewNote }) }}</Message>
          <p v-if="profile.submittedAt" class="mt-3 text-xs text-surface-500">{{ $t('tax.submittedOn', { date: fmtDate(profile.submittedAt) }) }}</p>

          <div class="mt-5 flex flex-wrap justify-end gap-2">
            <Button v-if="profile.declarationStatus !== 'Verified'" :label="$t('tax.saveDraft')" severity="secondary" outlined :loading="busy" @click="save(false)" />
            <Button :label="$t('tax.submit')" icon="pi pi-send" :loading="busy" @click="save(true)" />
          </div>
        </div>
        <div class="hcm-card h-fit">
          <p class="text-sm text-surface-500">{{ $t('tax.total') }}</p>
          <p class="mt-1 text-3xl font-semibold" dir="ltr">{{ fmtNumber(Object.entries(profile.indiaDeclarations).filter(([k]) => k !== 'METRO' && k !== 'RENT').reduce((s, [, v]) => s + (v || 0), 0), 0) }}</p>
        </div>
      </div>

      <!-- United States: W-4 -->
      <div v-else-if="profile.countryCode === 'US'" class="hcm-card max-w-2xl">
        <h3 class="font-semibold">{{ $t('tax.w4') }} · {{ profile.taxYearLabel }}</h3>
        <p class="mb-4 text-sm text-surface-500">{{ $t('tax.w4Hint') }}</p>
        <div class="space-y-4">
          <div><label class="mb-1 block text-sm font-medium" for="filing">{{ $t('tax.filingStatus') }}</label>
            <Select v-model="profile.usFilingStatus" input-id="filing" :options="filingStatuses" option-label="label" option-value="value" fluid /></div>
          <div v-for="f in (['usDependentsCredit', 'usOtherIncome', 'usDeductions', 'usExtraWithholding'] as const)" :key="f">
            <label class="mb-1 block text-sm font-medium" :for="f">{{ $t(`tax.${{ usDependentsCredit: 'dependentsCredit', usOtherIncome: 'otherIncome', usDeductions: 'deductions', usExtraWithholding: 'extraWithholding' }[f]}`) }}</label>
            <InputNumber v-model="profile[f]" :input-id="f" :min="0" mode="decimal" :max-fraction-digits="2" fluid dir="ltr" />
          </div>
        </div>
        <div class="mt-5 flex justify-end"><Button :label="$t('common.save')" icon="pi pi-check" :loading="busy" @click="save(false)" /></div>
      </div>

      <!-- United Kingdom: read-only, set by payroll -->
      <div v-else class="hcm-card max-w-2xl">
        <h3 class="mb-4 font-semibold">{{ profile.taxYearLabel }}</h3>
        <dl class="grid grid-cols-[auto_1fr] gap-x-6 gap-y-3 text-sm">
          <dt class="text-surface-500">{{ $t('tax.ukTaxCode') }}</dt>
          <dd class="font-medium" dir="ltr">{{ profile.ukTaxCode ?? $t('tax.defaultCode') }}</dd>
          <dt class="text-surface-500">{{ $t('tax.studentLoans') }}</dt>
          <dd class="font-medium" dir="ltr">{{ profile.ukStudentLoanPlans.length ? profile.ukStudentLoanPlans.map(p => p === 'PG' ? 'PG' : `Plan ${p}`).join(', ') : '—' }}</dd>
        </dl>
        <Message severity="info" :closable="false" class="mt-4">{{ $t('tax.setByPayroll') }}</Message>
      </div>
    </template>
  </div>
</template>
