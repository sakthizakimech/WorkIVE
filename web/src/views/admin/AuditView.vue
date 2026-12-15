<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import ReportTable from '@/components/ReportTable.vue'
import { http } from '@/api/http'
import type { ReportResult } from '@/api/types'
import { useNotify } from '@/composables/useNotify'

/** Audit trail: runs the standard "sec.audit" report with quick filters (days, entity, user). */
const notify = useNotify()
const reportId = ref<string | null>(null)
const result = ref<ReportResult | null>(null)
const loading = ref(false)
const days = ref(30)
const entityType = ref('')
const user = ref('')
const page = ref(1)
const extraFilters = () => [
  { field: 'at', op: 'InLastDays', value: days.value, value2: null },
  ...(entityType.value ? [{ field: 'entityType', op: 'Contains', value: entityType.value, value2: null }] : []),
  ...(user.value ? [{ field: 'userName', op: 'Contains', value: user.value, value2: null }] : [])
]
async function run(p = 1, size = 100) {
  if (!reportId.value) return
  page.value = p; loading.value = true
  result.value = (await notify.attempt(() => http.post<ReportResult>(`/reports/${reportId.value}/run`, { parameters: {}, extraFilters: extraFilters(), page: p, pageSize: size }))) ?? result.value
  loading.value = false
}
onMounted(async () => {
  const list = await http.get<{ id: string; code: string }[]>('/reports').catch(() => [])
  reportId.value = list.find(r => r.code === 'sec.audit')?.id ?? null
  run()
})
const exportFile = () => notify.attempt(() => http.download(`/reports/${reportId.value}/export`, { method: 'POST', body: { format: 'Excel', parameters: {} } }))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.audit')" :subtitle="$t('admin.auditSubtitle')">
      <RouterLink v-slot="{ navigate }" to="/admin/security" custom><Button :label="$t('admin.loginHistory')" icon="pi pi-sign-in" outlined @click="navigate" /></RouterLink>
      <Button v-if="reportId" :label="$t('common.export')" icon="pi pi-download" outlined @click="exportFile" />
    </PageHeader>
    <Message v-if="!reportId" severity="warn" :closable="false">{{ $t('admin.auditUnavailable') }}</Message>
    <template v-else>
      <div class="hcm-card mb-4 flex flex-wrap items-end gap-3">
        <div class="w-32"><label class="hcm-label">{{ $t('admin.lastDays') }}</label><InputNumber v-model="days" :min="1" :max="3650" class="w-full" input-class="w-full" /></div>
        <div class="w-48"><label class="hcm-label">{{ $t('admin.entity') }}</label><InputText v-model="entityType" class="w-full" placeholder="Employee" /></div>
        <div class="w-48"><label class="hcm-label">{{ $t('fields.user') }}</label><InputText v-model="user" class="w-full" /></div>
        <Button :label="$t('common.apply')" icon="pi pi-filter" @click="run()" />
      </div>
      <div class="hcm-card"><ReportTable v-if="result" :result="result" :loading="loading" @page="(p, s) => run(p, s)" /></div>
    </template>
  </div>
</template>
