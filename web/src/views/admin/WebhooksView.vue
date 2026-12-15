<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDateTime } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const subs = ref<Model[]>([])
const load = async () => (subs.value = (await notify.attempt(() => http.get<Model[]>('/integrations/webhooks'))) ?? [])
onMounted(load)
const dialog = ref<Model | null>(null)
const fields: FieldDef[] = [{ key: 'name', required: true }, { key: 'url', type: 'url', required: true, placeholder: 'https://' }, { key: 'events', type: 'multiselect', options: 'webhookEvents', required: true, span: 2 }]
const secret = ref<string | null>(null)
async function create() {
  const r = await notify.attempt(() => http.post<{ id: string; secret: string }>('/integrations/webhooks', dialog.value))
  if (r) { secret.value = r.secret; dialog.value = null; load() }
}
async function rotate(s: Model) {
  if (!(await notify.ask('admin.confirmRotate'))) return
  const r = await notify.attempt(() => http.post<{ secret: string }>(`/integrations/webhooks/${s.id}/rotate-secret`))
  if (r) secret.value = r.secret
}
async function test(s: Model) {
  const r = await notify.attempt(() => http.post<{ statusCode: number | null; succeeded: boolean; error: string | null }>(`/integrations/webhooks/${s.id}/test`))
  if (r) (r.succeeded ? notify.success('admin.webhookTestOk', String(r.statusCode)) : notify.warn('admin.webhookTestFailed', r.error ?? String(r.statusCode)))
  load()
}
async function remove(s: Model) {
  if (!(await notify.ask('common.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/integrations/webhooks/${s.id}`), 'common.deleted')) !== undefined) load()
}
const deliveriesFor = ref<Model | null>(null)
const deliveries = ref<Model[]>([])
async function openDeliveries(s: Model) {
  deliveriesFor.value = s
  deliveries.value = (await http.get<PagedResult<Model>>(`/integrations/webhooks/${s.id}/deliveries`, { pageSize: 50 }).catch(() => null))?.items ?? []
}
const copy = (s: string) => navigator.clipboard.writeText(s).then(() => notify.success('common.copied'))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.webhooks')" :subtitle="$t('admin.webhooksSubtitle')"><Button :label="$t('admin.newWebhook')" icon="pi pi-plus" @click="dialog = { events: [] }" /></PageHeader>
    <Message severity="secondary" :closable="false" class="mb-4">{{ $t('admin.webhookSignature') }}</Message>
    <div class="hcm-card">
      <DataTable :value="subs" size="small">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column :header="$t('fields.name')"><template #body="{ data }"><span class="font-medium">{{ data.name }}</span><span class="block break-all text-xs text-surface-500" dir="ltr">{{ data.url }}</span></template></Column>
        <Column :header="$t('admin.events')"><template #body="{ data }"><span class="flex flex-wrap gap-1"><Tag v-for="e in data.events" :key="e" :value="e" severity="secondary" class="!text-[10px]" /></span></template></Column>
        <Column :header="$t('admin.lastDelivery')"><template #body="{ data }">{{ fmtDateTime(data.lastDeliveryAt) || '—' }} <i v-if="data.lastDeliverySucceeded === false" class="pi pi-times-circle text-red-500" /><i v-else-if="data.lastDeliverySucceeded" class="pi pi-check-circle text-green-600" /></template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><Tag :value="data.isActive ? $t('common.active') : $t('admin.disabledFailures', { n: data.consecutiveFailures })" :severity="data.isActive ? 'success' : 'danger'" /></template></Column>
        <Column body-class="text-end whitespace-nowrap">
          <template #body="{ data }">
            <Button icon="pi pi-send" text rounded v-tooltip="$t('admin.sendTest')" @click="test(data)" />
            <Button icon="pi pi-history" text rounded v-tooltip="$t('admin.deliveries')" @click="openDeliveries(data)" />
            <Button icon="pi pi-key" text rounded v-tooltip="$t('admin.rotateSecret')" @click="rotate(data)" />
            <Button icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="remove(data)" />
          </template>
        </Column>
      </DataTable>
    </div>
    <Dialog :visible="!!dialog" modal :header="$t('admin.newWebhook')" :style="{ width: '36rem' }" @update:visible="v => !v && (dialog = null)">
      <DynamicForm v-if="dialog" :fields="fields" :model="dialog" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = null" /><Button :label="$t('common.create')" :disabled="!dialog?.name || !dialog?.url || !dialog?.events?.length" @click="create" /></template>
    </Dialog>
    <Dialog :visible="!!secret" modal :header="$t('admin.signingSecret')" :style="{ width: '34rem' }" @update:visible="v => !v && (secret = null)">
      <Message severity="warn" :closable="false">{{ $t('admin.showOnce') }}</Message>
      <p class="mt-3 flex items-center justify-between gap-2 break-all rounded bg-surface-100 p-3 font-mono text-sm dark:bg-surface-800" dir="ltr">{{ secret }}<Button icon="pi pi-copy" text rounded :aria-label="$t('common.copy')" @click="copy(secret!)" /></p>
    </Dialog>
    <Dialog :visible="!!deliveriesFor" modal :header="`${$t('admin.deliveries')} — ${deliveriesFor?.name}`" :style="{ width: '52rem' }" :breakpoints="{ '900px': '96vw' }" @update:visible="v => !v && (deliveriesFor = null)">
      <DataTable :value="deliveries" size="small" data-key="id">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column :header="$t('fields.date')"><template #body="{ data }">{{ fmtDateTime(data.at) }}</template></Column>
        <Column field="eventType" :header="$t('admin.event')" />
        <Column field="attempt" header="#" />
        <Column :header="$t('fields.status')"><template #body="{ data }"><Tag :value="data.responseStatus ?? '—'" :severity="data.succeeded ? 'success' : 'danger'" /><span v-if="data.error" class="ms-1 text-xs text-red-500">{{ data.error }}</span></template></Column>
        <Column :header="$t('admin.payload')"><template #body="{ data }"><details><summary class="cursor-pointer text-xs text-primary-600">JSON</summary><pre class="max-w-md overflow-auto text-[10px]" dir="ltr">{{ data.payload }}</pre></details></template></Column>
      </DataTable>
    </Dialog>
  </div>
</template>
