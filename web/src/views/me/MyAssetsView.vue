<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const assets = ref<Model[]>([])
const requests = ref<Model[]>([])
const dialog = ref(false)
const model = ref<Model>({})
const openId = ref<string | null>(null)
const fields: FieldDef[] = [
  { key: 'categoryId', type: 'select', options: 'assetCategories', required: true, span: 2 },
  { key: 'neededBy', type: 'date' }, { key: 'justification', type: 'textarea', required: true, span: 2 }
]
async function load() {
  const [a, r] = await Promise.allSettled([http.get<Model[]>('/me/assets'), http.get<Model[]>('/assets/requests', { mine: true })])
  if (a.status === 'fulfilled') assets.value = a.value
  if (r.status === 'fulfilled') requests.value = r.value
}
onMounted(load)
async function submit() {
  const ok = await notify.attempt(() => http.post('/assets/requests', model.value), 'assets.requestSubmitted')
  if (ok !== undefined) { dialog.value = false; load() }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myAssets')"><Button :label="$t('assets.requestAsset')" icon="pi pi-plus" @click="model = {}; dialog = true" /></PageHeader>
    <EmptyState v-if="!assets.length" icon="pi pi-box" :title="$t('assets.noneAssigned')" />
    <div v-else class="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
      <div v-for="a in assets" :key="a.id" class="hcm-card flex gap-3">
        <div class="flex h-12 w-12 shrink-0 items-center justify-center rounded-xl bg-primary-50 text-primary-600 dark:bg-primary-900/30"><i class="pi pi-box text-xl" /></div>
        <div class="min-w-0">
          <p class="font-medium">{{ a.name }}</p>
          <p class="text-sm text-surface-500">{{ a.categoryName }} · <span dir="ltr">{{ a.tag }}</span></p>
          <p v-if="a.serialNumber" class="text-xs text-surface-400" dir="ltr">S/N {{ a.serialNumber }}</p>
          <p v-if="a.warrantyExpiry" class="text-xs text-surface-400">{{ $t('assets.warrantyUntil', { date: fmtDate(a.warrantyExpiry) }) }}</p>
        </div>
      </div>
    </div>
    <div class="hcm-card mt-5">
      <h3 class="mb-3 font-semibold">{{ $t('assets.myRequests') }}</h3>
      <DataTable :value="requests" size="small">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="categoryName" :header="$t('fields.category')" />
        <Column field="justification" :header="$t('fields.justification')" />
        <Column :header="$t('fields.neededBy')"><template #body="{ data }">{{ fmtDate(data.neededBy) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.fulfilledAt ? 'Fulfilled' : data.status" enum-name="WorkflowStatus" /></template></Column>
        <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.workflowInstanceId" icon="pi pi-sitemap" text rounded :aria-label="$t('workflow.trail')" @click="openId = data.workflowInstanceId" /></template></Column>
      </DataTable>
    </div>
    <WorkflowDialog :instance-id="openId" @close="openId = null" @changed="openId = null; load()" />
    <Dialog v-model:visible="dialog" modal :header="$t('assets.requestAsset')" :style="{ width: '30rem' }" :breakpoints="{ '640px': '96vw' }">
      <DynamicForm :fields="fields" :model="model" />
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = false" />
        <Button :label="$t('common.submit')" :disabled="!model.categoryId || !model.justification" @click="submit" />
      </template>
    </Dialog>
  </div>
</template>
