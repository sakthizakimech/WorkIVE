<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Message from 'primevue/message'
import ToggleSwitch from 'primevue/toggleswitch'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Dialog from 'primevue/dialog'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtDateTime } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Consent { id: string; purpose: string; policyVersion: string; grantedAt: string; withdrawnAt: string | null }
const PURPOSES = ['privacy-policy', 'analytics', 'marketing', 'biometric']
const notify = useNotify()
const status = ref<{ currentPolicyVersion: string; requiresConsent: boolean; consents: Consent[] } | null>(null)
const requests = ref<Model[]>([])
const dialog = ref(false)
const model = ref<Model>({ type: 'Export', notes: '' })
const fields: FieldDef[] = [{ key: 'type', type: 'select', options: 'enum:DataSubjectRequestType', required: true, span: 2 }, { key: 'notes', type: 'textarea', span: 2 }]
async function load() {
  status.value = await http.get('/me/consents')
  requests.value = (await http.get<PagedResult<Model>>('/privacy/requests', { mine: true, pageSize: 50 })).items
}
onMounted(() => load().catch(notify.error))
const active = (purpose: string) => status.value?.consents.find(c => c.purpose === purpose && !c.withdrawnAt)
async function toggle(purpose: string, on: boolean) {
  await notify.attempt(() => (on ? http.post(`/me/consents/${purpose}`) : http.delete(`/me/consents/${purpose}`)), on ? 'privacy.consentGranted' : 'privacy.consentWithdrawn')
  load()
}
async function submit() {
  if (model.value.type === 'Erasure' && !(await notify.ask('privacy.erasureWarning', { danger: true }))) return
  const ok = await notify.attempt(() => http.post('/privacy/requests', model.value), 'privacy.requestSubmitted')
  if (ok !== undefined) { dialog.value = false; load() }
}
const download = (id: string) => notify.attempt(() => http.download(`/files/${id}`))
</script>

<template>
  <div class="mx-auto max-w-4xl">
    <PageHeader :title="$t('nav.myPrivacy')" :subtitle="$t('privacy.subtitle')" />
    <Message v-if="status?.requiresConsent" severity="warn" :closable="false" class="mb-4">{{ $t('privacy.policyUpdated', { version: status.currentPolicyVersion }) }}</Message>
    <div class="hcm-card">
      <h3 class="mb-3 font-semibold">{{ $t('privacy.consents') }}</h3>
      <div v-for="p in PURPOSES" :key="p" class="flex items-center justify-between gap-4 border-b border-surface-100 py-3 last:border-0 dark:border-surface-800">
        <div>
          <p class="font-medium">{{ $t(`privacy.purpose.${p}`) }}</p>
          <p class="text-sm text-surface-500">{{ $t(`privacy.purposeHint.${p}`) }}</p>
          <p v-if="active(p)" class="text-xs text-surface-400">{{ $t('privacy.grantedOn', { date: fmtDateTime(active(p)!.grantedAt), version: active(p)!.policyVersion }) }}</p>
        </div>
        <ToggleSwitch :model-value="!!active(p)" @update:model-value="v => toggle(p, v)" />
      </div>
    </div>
    <div class="hcm-card mt-4">
      <div class="mb-3 flex items-center justify-between">
        <h3 class="font-semibold">{{ $t('privacy.myRequests') }}</h3>
        <Button :label="$t('privacy.newRequest')" icon="pi pi-plus" size="small" @click="model = { type: 'Export', notes: '' }; dialog = true" />
      </div>
      <DataTable :value="requests" size="small">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column :header="$t('fields.type')"><template #body="{ data }">{{ $t(`enums.DataSubjectRequestType.${data.type}`) }}</template></Column>
        <Column :header="$t('fields.requestedAt')"><template #body="{ data }">{{ fmtDate(data.requestedAt) }}</template></Column>
        <Column :header="$t('fields.dueAt')"><template #body="{ data }">{{ fmtDate(data.dueAt) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="DataSubjectRequestStatus" /></template></Column>
        <Column field="notes" :header="$t('fields.notes')" />
        <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.resultFileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="download(data.resultFileId)" /></template></Column>
      </DataTable>
    </div>
    <Dialog v-model:visible="dialog" modal :header="$t('privacy.newRequest')" :style="{ width: '30rem' }" :breakpoints="{ '640px': '96vw' }">
      <p class="mb-3 text-sm text-surface-500">{{ $t('privacy.requestHint') }}</p>
      <DynamicForm :fields="fields" :model="model" />
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = false" />
        <Button :label="$t('common.submit')" @click="submit" />
      </template>
    </Dialog>
  </div>
</template>
