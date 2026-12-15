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
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtDateTime } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const keys = ref<Model[]>([])
const load = async () => (keys.value = (await notify.attempt(() => http.get<Model[]>('/security/api-keys'))) ?? [])
onMounted(load)
const dialog = ref<Model | null>(null)
const fields: FieldDef[] = [{ key: 'name', required: true, span: 2 }, { key: 'scopes', type: 'multiselect', options: 'permissions', required: true, span: 2, hint: 'admin.scopesHint' }, { key: 'expiresAt', type: 'date' }]
const created = ref<string | null>(null)
async function create() {
  const r = await notify.attempt(() => http.post<{ id: string; key: string }>('/security/api-keys', { ...dialog.value, expiresAt: dialog.value!.expiresAt ? `${dialog.value!.expiresAt}T23:59:59Z` : null }))
  if (r) { created.value = r.key; dialog.value = null; load() }
}
async function revoke(k: Model) {
  if (!(await notify.ask('admin.confirmRevokeKey', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/security/api-keys/${k.id}`), 'admin.keyRevoked')) !== undefined) load()
}
const copy = (s: string) => navigator.clipboard.writeText(s).then(() => notify.success('common.copied'))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.apiKeys')" :subtitle="$t('admin.apiKeysSubtitle')"><Button :label="$t('admin.newKey')" icon="pi pi-plus" @click="dialog = { scopes: [] }" /></PageHeader>
    <Message severity="secondary" :closable="false" class="mb-4">{{ $t('admin.apiKeyUsage') }} <code dir="ltr">X-Api-Key: hcm_…</code></Message>
    <div class="hcm-card">
      <DataTable :value="keys" size="small">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="name" :header="$t('fields.name')" />
        <Column :header="$t('admin.prefix')"><template #body="{ data }"><code dir="ltr">{{ data.prefix }}…</code></template></Column>
        <Column :header="$t('admin.scopes')"><template #body="{ data }"><span class="flex flex-wrap gap-1"><Tag v-for="s in data.scopes.slice(0, 4)" :key="s" :value="s" severity="secondary" class="!text-[10px]" /><span v-if="data.scopes.length > 4" class="text-xs text-surface-500">+{{ data.scopes.length - 4 }}</span></span></template></Column>
        <Column :header="$t('fields.expiresAt')"><template #body="{ data }">{{ fmtDate(data.expiresAt) || $t('admin.never') }}</template></Column>
        <Column :header="$t('admin.lastUsed')"><template #body="{ data }">{{ fmtDateTime(data.lastUsedAt) || '—' }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><Tag :value="data.isRevoked ? $t('admin.revoked') : $t('common.active')" :severity="data.isRevoked ? 'danger' : 'success'" /></template></Column>
        <Column body-class="text-end"><template #body="{ data }"><Button v-if="!data.isRevoked" :label="$t('admin.revoke')" text size="small" severity="danger" @click="revoke(data)" /></template></Column>
      </DataTable>
    </div>
    <Dialog :visible="!!dialog" modal :header="$t('admin.newKey')" :style="{ width: '36rem' }" @update:visible="v => !v && (dialog = null)">
      <DynamicForm v-if="dialog" :fields="fields" :model="dialog" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = null" /><Button :label="$t('common.create')" :disabled="!dialog?.name || !dialog?.scopes?.length" @click="create" /></template>
    </Dialog>
    <Dialog :visible="!!created" modal :header="$t('admin.keyCreated')" :style="{ width: '34rem' }" @update:visible="v => !v && (created = null)">
      <Message severity="warn" :closable="false">{{ $t('admin.showOnce') }}</Message>
      <p class="mt-3 flex items-center justify-between gap-2 break-all rounded bg-surface-100 p-3 font-mono text-sm dark:bg-surface-800" dir="ltr">{{ created }}<Button icon="pi pi-copy" text rounded :aria-label="$t('common.copy')" @click="copy(created!)" /></p>
    </Dialog>
  </div>
</template>
