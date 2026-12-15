<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import DataTable, { type DataTablePageEvent } from 'primevue/datatable'
import Column from 'primevue/column'
import InputText from 'primevue/inputtext'
import Select from 'primevue/select'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import { http } from '@/api/http'
import type { PagedResult } from '@/api/types'
import { enumOptions, type Option } from '@/resources/options'
import { fmtDate, fmtMoney } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface TenantRow { id: string; name: string; subdomain: string; status: string; country: string | null; planCode: string | null; subscriptionStatus: string | null; cycle: string | null; currency: string | null; mrr: number; employees: number; storageUsedBytes: number; trialEndsAt: string | null; createdAt: string }
const notify = useNotify()
const router = useRouter()
const rows = ref<TenantRow[]>([])
const total = ref(0)
const page = ref(1)
const pageSize = ref(25)
const search = ref('')
const status = ref<string | null>(null)
const planCode = ref<string | null>(null)
const plans = ref<Option[]>([])
const loading = ref(false)
let timer: ReturnType<typeof setTimeout> | undefined
async function load() {
  loading.value = true
  const r = await notify.attempt(() => http.get<PagedResult<TenantRow>>('/platform/tenants', { page: page.value, pageSize: pageSize.value, search: search.value || null, status: status.value, planCode: planCode.value }))
  if (r) { rows.value = r.items; total.value = r.total }
  loading.value = false
}
const debounced = () => { clearTimeout(timer); timer = setTimeout(() => { page.value = 1; load() }, 300) }
const onPage = (e: DataTablePageEvent) => { page.value = e.page + 1; pageSize.value = e.rows; load() }
onMounted(async () => {
  load()
  plans.value = (await http.get<{ plan: { code: string; name: string } }[]>('/platform/plans').catch(() => [])).map(p => ({ value: p.plan.code, label: p.plan.name }))
})
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.tenants')" :subtitle="$t('platform.tenantsSubtitle', { n: total })" />
    <div class="mb-3 flex flex-wrap gap-2">
      <InputText v-model="search" :placeholder="$t('common.search')" class="w-64" @input="debounced" />
      <Select v-model="status" :options="enumOptions('TenantStatus')" option-label="label" option-value="value" show-clear :placeholder="$t('common.status')" class="w-44" @change="debounced" />
      <Select v-model="planCode" :options="plans" option-label="label" option-value="value" show-clear :placeholder="$t('platform.plan')" class="w-44" @change="debounced" />
    </div>
    <div class="hcm-card !p-0">
      <DataTable :value="rows" lazy paginator :rows="pageSize" :total-records="total" :first="(page - 1) * pageSize" :rows-per-page-options="[25, 50, 100]" :loading="loading" size="small" striped-rows row-hover class="cursor-pointer" @page="onPage" @row-click="e => router.push(`/platform/tenants/${e.data.id}`)">
        <Column :header="$t('fields.name')"><template #body="{ data }"><div class="font-medium">{{ data.name }}</div><div class="text-xs text-surface-500" dir="ltr">{{ data.subdomain }}</div></template></Column>
        <Column :header="$t('common.status')"><template #body="{ data }"><StatusTag :value="data.status" /></template></Column>
        <Column field="country" :header="$t('fields.countryCode')" />
        <Column :header="$t('platform.plan')"><template #body="{ data }">{{ data.planCode ?? '—' }}<span v-if="data.cycle" class="text-xs text-surface-500"> · {{ data.cycle }}</span></template></Column>
        <Column :header="$t('platform.mrr')"><template #body="{ data }">{{ data.currency ? fmtMoney(data.mrr, data.currency) : '—' }}</template></Column>
        <Column field="employees" :header="$t('nav.employees')" />
        <Column :header="$t('platform.trialEnds')"><template #body="{ data }">{{ fmtDate(data.trialEndsAt) }}</template></Column>
        <Column :header="$t('fields.createdAt')"><template #body="{ data }">{{ fmtDate(data.createdAt) }}</template></Column>
      </DataTable>
    </div>
  </div>
</template>
