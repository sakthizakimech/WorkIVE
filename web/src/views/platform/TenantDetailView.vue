<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Textarea from 'primevue/textarea'
import InputNumber from 'primevue/inputnumber'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import { http } from '@/api/http'
import { enumLabel } from '@/resources/options'
import { fmtDate, fmtDateTime, fmtMoney } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Tenant { id: string; name: string; subdomain: string; status: string; country: string | null; planCode: string | null; subscriptionStatus: string | null; cycle: string | null; currency: string | null; mrr: number; employees: number; storageUsedBytes: number; trialEndsAt: string | null; createdAt: string; suspensionReason: string | null }
interface Invoice { id: string; number: string; status: string; currency: string; issuedAt: string; dueAt: string; paidAt: string | null; total: number }
interface Detail { tenant: Tenant; contactEmail: string | null; defaultCulture: string; defaultTimeZone: string; baseCurrency: string; onboardingStep: number; dedicatedDatabase: boolean; invoices: Invoice[] }
type Action = 'Suspend' | 'Reactivate' | 'Cancel' | 'ExtendTrial'
const route = useRoute()
const notify = useNotify()
const d = ref<Detail | null>(null)
const id = computed(() => String(route.params.id))
const load = async () => (d.value = (await notify.attempt(() => http.get<Detail>(`/platform/tenants/${id.value}`))) ?? null)
onMounted(load)

const action = ref<Action | null>(null)
const reason = ref('')
const days = ref(14)
const available = computed<Action[]>(() => {
  const s = d.value?.tenant.status
  if (!s) return []
  const list: Action[] = []
  if (s === 'Suspended' || s === 'Cancelled') list.push('Reactivate')
  else list.push('Suspend')
  if (s === 'Trial' || s === 'Onboarding') list.push('ExtendTrial')
  if (s !== 'Cancelled') list.push('Cancel')
  return list
})
const needsReason = computed(() => action.value === 'Suspend' || action.value === 'Cancel')
function open(a: Action) { action.value = a; reason.value = ''; days.value = 14 }
async function run() {
  const ok = await notify.attempt(() => http.post(`/platform/tenants/${id.value}/actions/${action.value}`, { reason: reason.value || null, days: action.value === 'ExtendTrial' ? days.value : null }), 'common.done')
  if (ok !== undefined) { action.value = null; load() }
}
const severity = (a: Action) => (a === 'Suspend' || a === 'Cancel' ? 'danger' : a === 'Reactivate' ? 'success' : 'secondary')
const mb = (b: number) => `${(b / 1048576).toFixed(1)} MB`
</script>

<template>
  <div v-if="d">
    <PageHeader :title="d.tenant.name" :subtitle="d.tenant.subdomain" back="/platform/tenants">
      <Button v-for="a in available" :key="a" :label="enumLabel('TenantAdminAction', a)" :severity="severity(a)" outlined @click="open(a)" />
    </PageHeader>
    <Message v-if="d.tenant.suspensionReason" severity="warn" :closable="false" class="mb-4">{{ $t('platform.suspendedFor', { reason: d.tenant.suspensionReason }) }}</Message>
    <div class="grid gap-4 lg:grid-cols-3">
      <div class="hcm-card">
        <h3 class="mb-2 font-semibold">{{ $t('platform.tenant') }}</h3>
        <dl class="grid grid-cols-2 gap-y-2 text-sm">
          <dt class="text-surface-500">{{ $t('common.status') }}</dt><dd><StatusTag :value="d.tenant.status" /></dd>
          <dt class="text-surface-500">{{ $t('fields.countryCode') }}</dt><dd>{{ d.tenant.country ?? '—' }}</dd>
          <dt class="text-surface-500">{{ $t('fields.contactEmail') }}</dt><dd class="truncate" dir="ltr">{{ d.contactEmail ?? '—' }}</dd>
          <dt class="text-surface-500">{{ $t('fields.defaultCulture') }}</dt><dd>{{ d.defaultCulture }}</dd>
          <dt class="text-surface-500">{{ $t('fields.defaultTimeZone') }}</dt><dd>{{ d.defaultTimeZone }}</dd>
          <dt class="text-surface-500">{{ $t('fields.baseCurrency') }}</dt><dd>{{ d.baseCurrency }}</dd>
          <dt class="text-surface-500">{{ $t('platform.onboardingStep') }}</dt><dd>{{ d.onboardingStep }}</dd>
          <dt class="text-surface-500">{{ $t('platform.dedicatedDatabase') }}</dt><dd>{{ d.dedicatedDatabase ? $t('common.yes') : $t('common.no') }}</dd>
          <dt class="text-surface-500">{{ $t('fields.createdAt') }}</dt><dd>{{ fmtDateTime(d.tenant.createdAt) }}</dd>
        </dl>
      </div>
      <div class="hcm-card">
        <h3 class="mb-2 font-semibold">{{ $t('platform.subscription') }}</h3>
        <dl class="grid grid-cols-2 gap-y-2 text-sm">
          <dt class="text-surface-500">{{ $t('platform.plan') }}</dt><dd>{{ d.tenant.planCode ?? '—' }}</dd>
          <dt class="text-surface-500">{{ $t('common.status') }}</dt><dd><StatusTag v-if="d.tenant.subscriptionStatus" :value="d.tenant.subscriptionStatus" /><span v-else>—</span></dd>
          <dt class="text-surface-500">{{ $t('platform.cycle') }}</dt><dd>{{ d.tenant.cycle ? enumLabel('BillingCycle', d.tenant.cycle) : '—' }}</dd>
          <dt class="text-surface-500">{{ $t('platform.mrr') }}</dt><dd>{{ d.tenant.currency ? fmtMoney(d.tenant.mrr, d.tenant.currency) : '—' }}</dd>
          <dt class="text-surface-500">{{ $t('platform.trialEnds') }}</dt><dd>{{ fmtDate(d.tenant.trialEndsAt) || '—' }}</dd>
        </dl>
      </div>
      <div class="hcm-card">
        <h3 class="mb-2 font-semibold">{{ $t('platform.usage') }}</h3>
        <div class="grid grid-cols-2 gap-3">
          <div class="rounded-lg bg-surface-50 p-3 dark:bg-surface-800"><div class="text-2xl font-bold">{{ d.tenant.employees }}</div><div class="text-xs text-surface-500">{{ $t('nav.employees') }}</div></div>
          <div class="rounded-lg bg-surface-50 p-3 dark:bg-surface-800"><div class="text-2xl font-bold">{{ mb(d.tenant.storageUsedBytes) }}</div><div class="text-xs text-surface-500">{{ $t('admin.storage') }}</div></div>
        </div>
      </div>
    </div>
    <h3 class="mb-3 mt-6 font-semibold">{{ $t('admin.invoices') }}</h3>
    <div class="hcm-card !p-0">
      <DataTable :value="d.invoices" size="small" striped-rows paginator :rows="10">
        <Column field="number" :header="$t('fields.number')" />
        <Column :header="$t('fields.date')"><template #body="{ data }">{{ fmtDate(data.issuedAt) }}</template></Column>
        <Column :header="$t('fields.total')"><template #body="{ data }">{{ fmtMoney(data.total, data.currency) }}</template></Column>
        <Column :header="$t('common.status')"><template #body="{ data }"><StatusTag :value="data.status" /></template></Column>
        <Column :header="$t('platform.paidAt')"><template #body="{ data }">{{ fmtDate(data.paidAt) }}</template></Column>
        <template #empty><p class="p-4 text-center text-sm text-surface-500">{{ $t('common.noData') }}</p></template>
      </DataTable>
    </div>
    <Dialog :visible="!!action" modal :header="action ? enumLabel('TenantAdminAction', action) : ''" :style="{ width: '28rem' }" @update:visible="v => !v && (action = null)">
      <div class="space-y-3">
        <p class="text-sm">{{ $t(`platform.actionHint.${action}`) }}</p>
        <div v-if="action === 'ExtendTrial'"><label class="hcm-label">{{ $t('platform.days') }}</label><InputNumber v-model="days" :min="1" :max="90" class="w-full" /></div>
        <div><label class="hcm-label">{{ $t('fields.reason') }}</label><Textarea v-model="reason" rows="3" class="w-full" /></div>
      </div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="action = null" /><Button :label="$t('common.confirm')" :severity="action ? severity(action) : undefined" :disabled="needsReason && !reason" @click="run" /></template>
    </Dialog>
  </div>
</template>
