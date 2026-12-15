<script setup lang="ts">
import { onMounted, ref } from 'vue'
import SelectButton from 'primevue/selectbutton'
import Tag from 'primevue/tag'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import SettingEditor, { type SettingDefinition } from '@/components/SettingEditor.vue'
import EmployeePicker from '@/components/EmployeePicker.vue'
import { http } from '@/api/http'
import type { PagedResult } from '@/api/types'
import type { Model } from '@/resources/types'
import { fmtDateTime } from '@/utils/format'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
const session = useSession()
const policy = ref<SettingDefinition | null>(null)
const rows = ref<Model[]>([])
const total = ref(0)
const page = ref(1)
const userId = ref<string | null>(null)
const succeeded = ref<boolean | null>(null)
const outcomes = [{ label: t('common.all'), value: null }, { label: t('admin.success'), value: true }, { label: t('admin.failed'), value: false }]
async function loadHistory() {
  const r = await http.get<PagedResult<Model>>('/security/login-history', { userId: userId.value, succeeded: succeeded.value, page: page.value, pageSize: 50 }).catch(() => null)
  rows.value = r?.items ?? []; total.value = r?.total ?? 0
}
onMounted(async () => {
  if (session.can(P.Security.PoliciesManage)) policy.value = (await http.get<SettingDefinition[]>('/config/settings/definitions').catch(() => [])).find(d => d.key === 'security.policy') ?? null
  if (session.can(P.Security.AuditView)) loadHistory()
})
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.security')" />
    <div v-if="policy" class="hcm-card mb-4"><SettingEditor :definition="policy" /></div>
    <div v-if="session.can(P.Security.AuditView)" class="hcm-card">
      <div class="mb-3 flex flex-wrap items-center gap-2">
        <h3 class="me-auto font-semibold">{{ $t('admin.loginHistory') }}</h3>
        <EmployeePicker v-model="userId" mode="user" class="w-64" @update:model-value="page = 1; loadHistory()" />
        <SelectButton v-model="succeeded" :options="outcomes" option-label="label" option-value="value" @update:model-value="page = 1; loadHistory()" />
      </div>
      <DataTable :value="rows" lazy paginator :rows="50" :total-records="total" :first="(page - 1) * 50" size="small" @page="e => { page = e.page + 1; loadHistory() }">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column :header="$t('fields.date')"><template #body="{ data }">{{ fmtDateTime(data.at) }}</template></Column>
        <Column field="userName" :header="$t('fields.user')" />
        <Column field="method" :header="$t('admin.method')" />
        <Column :header="$t('fields.status')"><template #body="{ data }"><Tag :value="data.succeeded ? $t('admin.success') : data.failureReason ?? $t('admin.failed')" :severity="data.succeeded ? 'success' : 'danger'" /></template></Column>
        <Column field="ipAddress" header="IP" />
        <Column :header="$t('admin.device')"><template #body="{ data }"><span class="line-clamp-1 max-w-72 text-xs text-surface-500" :title="data.userAgent">{{ data.userAgent }}</span></template></Column>
      </DataTable>
    </div>
  </div>
</template>
