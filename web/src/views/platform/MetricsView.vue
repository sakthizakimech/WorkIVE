<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Chart from 'primevue/chart'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import { fmtMoney, fmtNumber } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useI18n } from 'vue-i18n'

interface Amount { currency: string; amount: number }
interface Metrics {
  totalTenants: number; activeTenants: number; trialTenants: number; pastDueTenants: number; suspendedTenants: number; newTenants30d: number; churnedTenants30d: number
  trialConversionRate: number; mrr: Amount[]; arr: Amount[]; revenue30d: Amount[]; byPlan: { planCode: string; planName: string; tenants: number; mrr: Amount[] }[]
  signups: { month: string; signups: number; cancellations: number }[]; totalEmployees: number
}
const notify = useNotify()
const { t } = useI18n()
const m = ref<Metrics | null>(null)
onMounted(async () => (m.value = (await notify.attempt(() => http.get<Metrics>('/platform/metrics'))) ?? null))
const money = (list: Amount[]) => (list.length ? list.map(a => fmtMoney(a.amount, a.currency)).join(' · ') : '—')
const kpis = computed(() => m.value ? [
  { label: 'platform.totalTenants', value: fmtNumber(m.value.totalTenants, 0), icon: 'pi pi-building' },
  { label: 'platform.activeTenants', value: fmtNumber(m.value.activeTenants, 0), icon: 'pi pi-check-circle' },
  { label: 'platform.trialTenants', value: fmtNumber(m.value.trialTenants, 0), icon: 'pi pi-hourglass' },
  { label: 'platform.pastDue', value: fmtNumber(m.value.pastDueTenants, 0), icon: 'pi pi-exclamation-triangle' },
  { label: 'platform.suspended', value: fmtNumber(m.value.suspendedTenants, 0), icon: 'pi pi-ban' },
  { label: 'platform.new30d', value: fmtNumber(m.value.newTenants30d, 0), icon: 'pi pi-plus-circle' },
  { label: 'platform.churned30d', value: fmtNumber(m.value.churnedTenants30d, 0), icon: 'pi pi-minus-circle' },
  { label: 'platform.trialConversion', value: `${fmtNumber(m.value.trialConversionRate * (m.value.trialConversionRate <= 1 ? 100 : 1), 1)}%`, icon: 'pi pi-percentage' },
  { label: 'platform.totalEmployees', value: fmtNumber(m.value.totalEmployees, 0), icon: 'pi pi-users' }
] : [])
const signupChart = computed(() => m.value && {
  labels: m.value.signups.map(s => s.month),
  datasets: [
    { label: t('platform.signups'), data: m.value.signups.map(s => s.signups), backgroundColor: '#0d9488' },
    { label: t('platform.cancellations'), data: m.value.signups.map(s => s.cancellations), backgroundColor: '#f87171' }
  ]
})
const planChart = computed(() => m.value && {
  labels: m.value.byPlan.map(p => p.planName),
  datasets: [{ data: m.value.byPlan.map(p => p.tenants), backgroundColor: ['#0d9488', '#6366f1', '#f59e0b', '#ec4899', '#64748b', '#22c55e'] }]
})
</script>

<template>
  <div v-if="m">
    <PageHeader :title="$t('nav.metrics')" />
    <div class="grid gap-4 md:grid-cols-3">
      <div v-for="x in [{ k: 'platform.mrr', v: m.mrr }, { k: 'platform.arr', v: m.arr }, { k: 'platform.revenue30d', v: m.revenue30d }]" :key="x.k" class="hcm-card">
        <div class="text-xs uppercase text-surface-500">{{ $t(x.k) }}</div><div class="mt-1 text-xl font-bold">{{ money(x.v) }}</div>
      </div>
    </div>
    <div class="mt-4 grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-9">
      <div v-for="k in kpis" :key="k.label" class="hcm-card !p-3"><i :class="k.icon" class="text-primary-500" /><div class="mt-1 text-lg font-semibold">{{ k.value }}</div><div class="text-[11px] text-surface-500">{{ $t(k.label) }}</div></div>
    </div>
    <div class="mt-4 grid gap-4 lg:grid-cols-3">
      <div class="hcm-card lg:col-span-2"><h3 class="mb-2 font-semibold">{{ $t('platform.signupsTrend') }}</h3><div class="h-72"><Chart type="bar" :data="signupChart ?? undefined" :options="{ maintainAspectRatio: false, plugins: { legend: { position: 'bottom' } } }" class="h-full" /></div></div>
      <div class="hcm-card"><h3 class="mb-2 font-semibold">{{ $t('platform.tenantsByPlan') }}</h3><div class="h-72"><Chart type="doughnut" :data="planChart ?? undefined" :options="{ maintainAspectRatio: false, plugins: { legend: { position: 'bottom' } } }" class="h-full" /></div></div>
    </div>
    <div class="hcm-card mt-4 !p-0">
      <DataTable :value="m.byPlan" size="small" striped-rows>
        <Column field="planName" :header="$t('platform.plan')" />
        <Column field="tenants" :header="$t('nav.tenants')" />
        <Column :header="$t('platform.mrr')"><template #body="{ data }">{{ money(data.mrr) }}</template></Column>
      </DataTable>
    </div>
  </div>
</template>
