<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import Button from 'primevue/button'
import Message from 'primevue/message'
import Skeleton from 'primevue/skeleton'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import type { Payslip } from '@/api/types'
import { fmtDate, fmtMoney, fmtNumber, monthName } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'

const route = useRoute()
const notify = useNotify()
const session = useSession()
const slip = ref<Payslip | null>(null)
onMounted(async () => { slip.value = (await notify.attempt(() => http.get<Payslip>(`/payroll/payslips/${route.params.id}`))) ?? null })
const earnings = computed(() => slip.value?.lines.filter(l => l.type === 'Earning') ?? [])
const deductions = computed(() => slip.value?.lines.filter(l => l.type === 'Deduction') ?? [])
const employer = computed(() => slip.value?.lines.filter(l => l.type === 'EmployerContribution') ?? [])
const print = () => window.print()
const back = computed(() => (route.path.startsWith('/me') ? '/me/payslips' : slip.value ? `/payroll/runs/${slip.value.payrollRunId}` : '/payroll/runs'))
</script>

<template>
  <div>
    <PageHeader :title="slip ? `${$t('nav.payslip')} — ${monthName(slip.month, slip.year)}` : $t('nav.payslip')" :back="back">
      <Button v-if="slip" :label="$t('common.print')" icon="pi pi-print" outlined class="no-print" @click="print" />
      <Button v-if="slip" :label="$t('common.download')" icon="pi pi-file-pdf" class="no-print" @click="notify.attempt(() => http.download(`/payroll/payslips/${slip!.id}/pdf`))" />
    </PageHeader>
    <Skeleton v-if="!slip" height="24rem" />
    <div v-else class="hcm-card mx-auto max-w-4xl !p-6">
      <div class="flex flex-wrap justify-between gap-4 border-b border-surface-200 pb-4 dark:border-surface-700">
        <div>
          <p class="text-lg font-semibold">{{ session.me?.tenantName }}</p>
          <p class="text-sm text-surface-500">{{ $t('payroll.periodRange', { from: fmtDate(slip.periodStart), to: fmtDate(slip.periodEnd) }) }}</p>
        </div>
        <div class="text-end">
          <p class="font-semibold">{{ slip.employeeName }}</p>
          <p class="text-sm text-surface-500">{{ slip.employeeNumber }}</p>
          <p v-if="slip.bankName" class="text-sm text-surface-500">{{ slip.bankName }} · <span dir="ltr">{{ slip.bankAccountMasked }}</span></p>
        </div>
      </div>
      <div class="grid grid-cols-2 gap-3 border-b border-surface-200 py-4 text-sm sm:grid-cols-4 dark:border-surface-700">
        <div><p class="text-surface-500">{{ $t('payroll.workingDays') }}</p><p class="font-medium">{{ fmtNumber(slip.workingDays, 1) }}</p></div>
        <div><p class="text-surface-500">{{ $t('payroll.paidDays') }}</p><p class="font-medium">{{ fmtNumber(slip.paidDays, 1) }}</p></div>
        <div><p class="text-surface-500">{{ $t('payroll.lopDays') }}</p><p class="font-medium">{{ fmtNumber(slip.lopDays, 1) }}</p></div>
        <div><p class="text-surface-500">{{ $t('payroll.overtimeHours') }}</p><p class="font-medium">{{ fmtNumber(slip.overtimeHours, 1) }}</p></div>
      </div>
      <div class="grid gap-6 py-4 md:grid-cols-2">
        <div v-for="[title, lines, total] in ([['payroll.earnings', earnings, slip.grossEarnings], ['payroll.deductions', deductions, slip.totalDeductions]] as const)" :key="title">
          <h3 class="mb-2 font-semibold">{{ $t(title) }}</h3>
          <div v-for="l in lines" :key="l.code" class="flex justify-between border-b border-dashed border-surface-200 py-1.5 text-sm dark:border-surface-700">
            <span>{{ l.name }}<span v-if="l.note" class="block text-xs text-surface-400">{{ l.note }}</span></span><span class="tabular-nums">{{ fmtMoney(l.amount, slip.currency) }}</span>
          </div>
          <div class="flex justify-between pt-2 font-semibold"><span>{{ $t('common.total') }}</span><span class="tabular-nums">{{ fmtMoney(total, slip.currency) }}</span></div>
        </div>
      </div>
      <div class="flex items-center justify-between rounded-xl bg-primary-50 p-4 dark:bg-primary-900/20">
        <span class="font-semibold">{{ $t('payroll.netPay') }}</span><span class="text-2xl font-bold text-primary-700 dark:text-primary-200">{{ fmtMoney(slip.netPay, slip.currency) }}</span>
      </div>
      <div v-if="employer.length" class="mt-4 text-sm text-surface-500">
        <p class="font-medium">{{ $t('payroll.employerContributions') }}</p>
        <p v-for="l in employer" :key="l.code">{{ l.name }}: {{ fmtMoney(l.amount, slip.currency) }}</p>
      </div>
      <Message v-if="slip.warnings" severity="warn" :closable="false" class="no-print mt-4">{{ slip.warnings }}</Message>
    </div>
  </div>
</template>
