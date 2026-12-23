<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import Button from 'primevue/button'
import SelectButton from 'primevue/selectbutton'
import InputNumber from 'primevue/inputnumber'
import Dialog from 'primevue/dialog'
import Textarea from 'primevue/textarea'
import Checkbox from 'primevue/checkbox'
import Tag from 'primevue/tag'
import ProgressBar from 'primevue/progressbar'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import { http } from '@/api/http'
import { enumLabel } from '@/resources/options'
import { fmtDate, fmtMoney } from '@/utils/format'
import { payInvoice } from '@/utils/razorpay'
import { useNotify } from '@/composables/useNotify'

interface Price { currency: string; monthlyPerEmployee: number; annualPerEmployee: number }
interface Plan { id: string; code: string; name: string; tier: string; description: string | null; maxEmployees: number; maxUsers: number; storageGb: number; trialDays: number; modules: string[]; features: string[]; prices: Price[] }
interface Subscription { planCode: string; planName: string; tier: string; status: string; billingCycle: string; currency: string; seats: number; unitPrice: number; recurringAmount: number; trialEndsAt: string | null; currentPeriodStart: string; currentPeriodEnd: string; cancelAtPeriodEnd: boolean; activeEmployees: number; maxEmployees: number; activeUsers: number; maxUsers: number; storageUsedBytes: number; storageGb: number; modules: string[] }
interface Invoice { id: string; number: string; status: string; currency: string; issuedAt: string; dueAt: string; paidAt: string | null; total: number; canPayOnline: boolean }
const notify = useNotify()
const route = useRoute()
const sub = ref<Subscription | null>(null)
const plans = ref<Plan[]>([])
const invoices = ref<Invoice[]>([])
const cycle = ref<'Monthly' | 'Annual'>('Monthly')
async function load() {
  const [s, p, i] = await Promise.all([
    notify.attempt(() => http.get<Subscription>('/tenant/subscription')),
    notify.attempt(() => http.get<Plan[]>('/public/plans')),
    notify.attempt(() => http.get<Invoice[]>('/tenant/invoices'))
  ])
  sub.value = s ?? null; plans.value = p ?? []; invoices.value = i ?? []
  if (s) cycle.value = s.billingCycle as 'Monthly' | 'Annual'
}
onMounted(() => {
  load()
  if (route.query.checkout === 'success') notify.success('admin.checkoutSuccess')
  if (route.query.checkout === 'cancelled') notify.warn('admin.checkoutCancelled')
})
const pct = (a: number, b: number) => (b ? Math.min(100, Math.round((a / b) * 100)) : 0)
const storageUsedGb = computed(() => (sub.value ? sub.value.storageUsedBytes / 1073741824 : 0))
const priceOf = (p: Plan) => {
  const cur = sub.value?.currency ?? 'USD'
  const pr = p.prices.find(x => x.currency === cur) ?? p.prices[0]
  return pr ? { currency: pr.currency, amount: cycle.value === 'Annual' ? pr.annualPerEmployee : pr.monthlyPerEmployee } : null
}

// Changing plan on an active subscription is prorated; while trialing / past due, checkout collects payment.
const seats = ref(10)
const target = ref<Plan | null>(null)
function choose(p: Plan) { target.value = p; seats.value = Math.max(sub.value?.activeEmployees ?? 1, sub.value?.seats ?? 1) }
const needsCheckout = computed(() => !sub.value || ['Trialing', 'PastDue', 'Cancelled', 'Expired'].includes(sub.value.status))
async function confirmPlan() {
  const p = target.value!
  if (needsCheckout.value) {
    const base = `${window.location.origin}/admin/billing`
    const r = await notify.attempt(() => http.post<{ invoiceId: string; checkoutUrl: string | null; paidImmediately: boolean }>('/tenant/subscription/checkout', { planCode: p.code, cycle: cycle.value, seats: seats.value, successUrl: `${base}?checkout=success`, cancelUrl: `${base}?checkout=cancelled` }))
    if (!r) return
    if (r.checkoutUrl && !r.paidImmediately) { window.location.href = r.checkoutUrl; return }
    if (!r.paidImmediately) { target.value = null; await pay(r.invoiceId); return }
    notify.success('admin.planChanged')
  } else {
    const r = await notify.attempt(() => http.post<{ prorationAmount: number; currency: string; invoiceId: string | null; awaitingPayment: boolean }>('/tenant/subscription/plan', { planCode: p.code, cycle: cycle.value }))
    if (!r) return
    if (r.awaitingPayment && r.invoiceId) { target.value = null; await pay(r.invoiceId); return }
    notify.success('admin.planChangedProrated', { amount: fmtMoney(r.prorationAmount, r.currency) })
  }
  target.value = null
  load()
}
const paying = ref<string | null>(null)
async function pay(invoiceId: string) {
  paying.value = invoiceId
  const outcome = await notify.attempt(() => payInvoice(invoiceId))
  paying.value = null
  if (outcome === 'paid') notify.success('admin.paymentReceived')
  if (outcome === 'dismissed') notify.warn('admin.paymentDismissed')
  load()
}
const cancelDialog = ref(false)
const cancelReason = ref('')
const atPeriodEnd = ref(true)
async function cancel() {
  if ((await notify.attempt(() => http.post('/tenant/subscription/cancel', { atPeriodEnd: atPeriodEnd.value, reason: cancelReason.value }), 'common.done')) !== undefined) { cancelDialog.value = false; load() }
}
const pdf = (i: Invoice) => notify.attempt(() => http.download(`/tenant/invoices/${i.id}/pdf`, { fileName: `${i.number}.pdf` }))
const cycles = computed(() => [{ value: 'Monthly', label: enumLabel('BillingCycle', 'Monthly') }, { value: 'Annual', label: enumLabel('BillingCycle', 'Annual') }])
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.billing')" :subtitle="$t('admin.billingSubtitle')" />
    <div v-if="sub" class="grid gap-4 lg:grid-cols-3">
      <div class="hcm-card lg:col-span-2">
        <div class="flex flex-wrap items-center gap-2">
          <h3 class="text-lg font-semibold">{{ sub.planName }}</h3><Tag :value="enumLabel('PlanTier', sub.tier)" severity="secondary" /><StatusTag :value="sub.status" />
          <Tag v-if="sub.cancelAtPeriodEnd" :value="$t('admin.cancelsAtPeriodEnd')" severity="warn" />
        </div>
        <p class="mt-1 text-sm text-surface-500">
          {{ fmtMoney(sub.recurringAmount, sub.currency) }} / {{ enumLabel('BillingCycle', sub.billingCycle) }} · {{ sub.seats }} {{ $t('admin.seats') }} · {{ $t('admin.period') }} {{ fmtDate(sub.currentPeriodStart) }} – {{ fmtDate(sub.currentPeriodEnd) }}
        </p>
        <Message v-if="sub.status === 'Trialing' && sub.trialEndsAt" severity="info" :closable="false" class="mt-3">{{ $t('admin.trialEnds', { date: fmtDate(sub.trialEndsAt) }) }}</Message>
        <Message v-if="sub.status === 'PastDue'" severity="warn" :closable="false" class="mt-3">{{ $t('admin.pastDueHint') }}</Message>
        <div class="mt-4 grid gap-4 sm:grid-cols-3">
          <div><div class="flex justify-between text-xs"><span>{{ $t('nav.employees') }}</span><span>{{ sub.activeEmployees }} / {{ sub.maxEmployees }}</span></div><ProgressBar :value="pct(sub.activeEmployees, sub.maxEmployees)" :show-value="false" class="!h-2" /></div>
          <div><div class="flex justify-between text-xs"><span>{{ $t('nav.users') }}</span><span>{{ sub.activeUsers }} / {{ sub.maxUsers }}</span></div><ProgressBar :value="pct(sub.activeUsers, sub.maxUsers)" :show-value="false" class="!h-2" /></div>
          <div><div class="flex justify-between text-xs"><span>{{ $t('admin.storage') }}</span><span>{{ storageUsedGb.toFixed(2) }} / {{ sub.storageGb }} GB</span></div><ProgressBar :value="pct(storageUsedGb, sub.storageGb)" :show-value="false" class="!h-2" /></div>
        </div>
        <div class="mt-3 flex flex-wrap gap-1"><Tag v-for="m in sub.modules" :key="m" :value="m" severity="secondary" class="!text-[11px]" /></div>
      </div>
      <div class="hcm-card flex flex-col justify-between gap-3">
        <p class="text-sm text-surface-500">{{ $t('admin.billingActionsHint') }}</p>
        <Button v-if="!sub.cancelAtPeriodEnd && sub.status !== 'Cancelled'" :label="$t('admin.cancelSubscription')" icon="pi pi-times" outlined severity="danger" @click="cancelDialog = true" />
      </div>
    </div>

    <div class="mb-3 mt-6 flex items-center justify-between"><h3 class="font-semibold">{{ $t('admin.plans') }}</h3><SelectButton v-model="cycle" :options="cycles" option-label="label" option-value="value" :allow-empty="false" /></div>
    <div class="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
      <div v-for="p in plans" :key="p.code" class="hcm-card flex flex-col" :class="p.code === sub?.planCode ? 'ring-2 ring-primary-500' : ''">
        <div class="flex items-center justify-between"><h4 class="font-semibold">{{ p.name }}</h4><Tag :value="enumLabel('PlanTier', p.tier)" severity="secondary" /></div>
        <p class="mt-2 text-2xl font-bold">{{ priceOf(p) ? fmtMoney(priceOf(p)!.amount, priceOf(p)!.currency) : '—' }}<span class="text-xs font-normal text-surface-500"> / {{ $t('admin.perEmployee') }} / {{ enumLabel('BillingCycle', cycle) }}</span></p>
        <p v-if="p.description" class="mt-1 text-sm text-surface-500">{{ p.description }}</p>
        <ul class="mt-3 flex-1 space-y-1 text-sm">
          <li><i class="pi pi-users me-1 text-xs" />{{ $t('admin.upToEmployees', { n: p.maxEmployees }) }}</li>
          <li><i class="pi pi-database me-1 text-xs" />{{ p.storageGb }} GB</li>
          <li v-for="m in p.modules" :key="m"><i class="pi pi-check me-1 text-xs text-green-600" />{{ m }}</li>
        </ul>
        <Button class="mt-3" :label="p.code === sub?.planCode && cycle === sub?.billingCycle ? $t('admin.currentPlan') : $t('admin.choosePlan')" :disabled="p.code === sub?.planCode && cycle === sub?.billingCycle && !needsCheckout" :outlined="p.code !== sub?.planCode" @click="choose(p)" />
      </div>
    </div>

    <h3 class="mb-3 mt-6 font-semibold">{{ $t('admin.invoices') }}</h3>
    <div class="hcm-card !p-0">
      <DataTable :value="invoices" size="small" striped-rows paginator :rows="12">
        <Column field="number" :header="$t('fields.number')" />
        <Column :header="$t('fields.date')"><template #body="{ data }">{{ fmtDate(data.issuedAt) }}</template></Column>
        <Column :header="$t('fields.dueDate')"><template #body="{ data }">{{ fmtDate(data.dueAt) }}</template></Column>
        <Column :header="$t('fields.total')"><template #body="{ data }">{{ fmtMoney(data.total, data.currency) }}</template></Column>
        <Column :header="$t('common.status')"><template #body="{ data }"><StatusTag :value="data.status" /></template></Column>
        <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.canPayOnline" :label="$t('admin.payNow')" icon="pi pi-credit-card" size="small" class="me-2" :loading="paying === data.id" :disabled="!!paying" @click="pay(data.id)" /><Button icon="pi pi-file-pdf" text rounded size="small" :aria-label="$t('common.download')" @click="pdf(data)" /></template></Column>
        <template #empty><p class="p-4 text-center text-sm text-surface-500">{{ $t('common.noData') }}</p></template>
      </DataTable>
    </div>

    <Dialog :visible="!!target" modal :header="target?.name" :style="{ width: '28rem' }" @update:visible="v => !v && (target = null)">
      <div v-if="target" class="space-y-3 text-sm">
        <p>{{ $t(needsCheckout ? 'admin.checkoutHint' : 'admin.prorationHint') }}</p>
        <div v-if="needsCheckout"><label class="hcm-label">{{ $t('admin.seats') }}</label><InputNumber v-model="seats" :min="1" class="w-full" /></div>
        <p v-if="priceOf(target) && needsCheckout" class="font-semibold">{{ fmtMoney(priceOf(target)!.amount * seats, priceOf(target)!.currency) }} / {{ enumLabel('BillingCycle', cycle) }}</p>
      </div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="target = null" /><Button :label="needsCheckout ? $t('admin.proceedToPayment') : $t('common.confirm')" @click="confirmPlan" /></template>
    </Dialog>
    <Dialog v-model:visible="cancelDialog" modal :header="$t('admin.cancelSubscription')" :style="{ width: '28rem' }">
      <div class="space-y-3">
        <label class="flex items-center gap-2 text-sm"><Checkbox v-model="atPeriodEnd" binary />{{ $t('admin.cancelAtPeriodEnd') }}</label>
        <div><label class="hcm-label">{{ $t('fields.reason') }}</label><Textarea v-model="cancelReason" rows="3" class="w-full" /></div>
      </div>
      <template #footer><Button :label="$t('common.back')" text severity="secondary" @click="cancelDialog = false" /><Button :label="$t('admin.cancelSubscription')" severity="danger" :disabled="!cancelReason" @click="cancel" /></template>
    </Dialog>
  </div>
</template>
