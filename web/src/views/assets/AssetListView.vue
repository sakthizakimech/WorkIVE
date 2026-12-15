<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import FieldInput from '@/components/FieldInput.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtMoney, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

const router = useRouter()
const notify = useNotify()
const session = useSession()
const rows = ref<Model[]>([])
const total = ref(0)
const page = ref(1)
const loading = ref(false)
const filters = reactive<Model>({ search: '', categoryId: null, status: null, branchId: null, employeeId: null, warrantyExpiringOnly: false })
const filterFields: FieldDef[] = [
  { key: 'categoryId', type: 'select', options: 'assetCategories' }, { key: 'status', type: 'select', options: 'enum:AssetStatus' },
  { key: 'branchId', type: 'select', options: 'branches' }, { key: 'employeeId', type: 'employee' }, { key: 'warrantyExpiringOnly', type: 'bool' }
]
async function load() {
  loading.value = true
  try {
    const r = await http.get<PagedResult<Model>>('/assets', { ...filters, search: filters.search || null, page: page.value, pageSize: 25 })
    rows.value = r.items; total.value = r.total
  } catch (e) { notify.error(e) } finally { loading.value = false }
}
onMounted(load)
const code = ref('')
async function lookup() {
  if (!code.value) return
  const id = await notify.attempt(() => http.get<string>(`/assets/lookup/${encodeURIComponent(code.value.trim())}`))
  if (id) router.push(`/assets/${id}`)
}
const dialog = ref<Model | null>(null)
const fields: FieldDef[] = [
  { key: 'tag', hint: 'hints.autoNumber' }, { key: 'name', required: true }, { key: 'categoryId', type: 'select', options: 'assetCategories', required: true },
  { key: 'condition', type: 'select', options: 'enum:AssetCondition', required: true }, { key: 'serialNumber' }, { key: 'manufacturer' }, { key: 'model' }, { key: 'vendor' },
  { key: 'invoiceNumber' }, { key: 'purchaseDate', type: 'date' }, { key: 'purchaseCost', type: 'decimal' }, { key: 'currency', type: 'select', options: 'currencies' },
  { key: 'warrantyExpiry', type: 'date' }, { key: 'nextMaintenanceDue', type: 'date' }, { key: 'legalEntityId', type: 'select', options: 'legalEntities' }, { key: 'branchId', type: 'select', options: 'branches' }
]
async function save() {
  const id = await notify.attempt(() => http.post<string>('/assets', { ...dialog.value, tag: dialog.value!.tag || null, attributesJson: '{}' }), 'assets.registered')
  if (id) { dialog.value = null; router.push(`/assets/${id}`) }
}
const importResult = ref<{ imported: number; errors: string[] } | null>(null)
async function importFile(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  ;(e.target as HTMLInputElement).value = ''
  if (!file) return
  importResult.value = (await notify.attempt(() => http.upload<{ imported: number; errors: string[] }>('/assets/import', file))) ?? null
  load()
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.assets')" :subtitle="$t('assets.count', { count: total })">
      <span class="flex"><InputText v-model="code" :placeholder="$t('assets.scanOrTag')" class="w-44 !rounded-e-none" @keyup.enter="lookup" /><Button icon="pi pi-qrcode" class="!rounded-s-none" :aria-label="$t('assets.lookup')" @click="lookup" /></span>
      <template v-if="session.can(P.Assets.Manage)">
        <label class="p-button p-component p-button-outlined cursor-pointer"><i class="pi pi-upload me-2" />{{ $t('common.import') }}<input type="file" accept=".csv,.xlsx" class="hidden" @change="importFile" /></label>
        <Button :label="$t('assets.register')" icon="pi pi-plus" @click="dialog = { condition: 'New', currency: 'AED', purchaseDate: isoDate(new Date()) }" />
      </template>
    </PageHeader>
    <Message v-if="importResult" :severity="importResult.errors.length ? 'warn' : 'success'" class="mb-4" @close="importResult = null">
      {{ $t('payroll.importedCount', { count: importResult.imported }) }}
      <ul v-if="importResult.errors.length" class="mt-1 list-disc ps-5 text-xs"><li v-for="(er, i) in importResult.errors.slice(0, 10)" :key="i">{{ er }}</li></ul>
    </Message>
    <div class="hcm-card mb-4 grid gap-3 sm:grid-cols-3 lg:grid-cols-7">
      <div class="lg:col-span-2"><label class="hcm-label">{{ $t('common.search') }}</label><InputText v-model="filters.search" class="w-full" @keyup.enter="page = 1; load()" /></div>
      <div v-for="f in filterFields" :key="f.key"><label class="hcm-label">{{ $t(`fields.${f.key}`) }}</label><FieldInput v-model="filters[f.key]" :field="f" /></div>
      <div class="flex items-end sm:col-span-3 lg:col-span-7 lg:justify-end"><Button :label="$t('common.apply')" icon="pi pi-filter" @click="page = 1; load()" /></div>
    </div>
    <div class="hcm-card">
      <DataTable :value="rows" lazy paginator :rows="25" :total-records="total" :first="(page - 1) * 25" :loading="loading" size="small" row-hover class="cursor-pointer"
        @page="e => { page = e.page + 1; load() }" @row-click="e => router.push(`/assets/${e.data.id}`)">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column :header="$t('fields.tag')"><template #body="{ data }"><span class="font-mono text-sm" dir="ltr">{{ data.tag }}</span></template></Column>
        <Column field="name" :header="$t('fields.name')" />
        <Column field="categoryName" :header="$t('fields.category')" />
        <Column :header="$t('fields.serialNumber')"><template #body="{ data }"><span dir="ltr">{{ data.serialNumber }}</span></template></Column>
        <Column field="currentEmployeeName" :header="$t('assets.assignedTo')" />
        <Column :header="$t('fields.warrantyExpiry')"><template #body="{ data }">{{ fmtDate(data.warrantyExpiry) }}</template></Column>
        <Column :header="$t('fields.purchaseCost')"><template #body="{ data }">{{ fmtMoney(data.purchaseCost, data.currency) }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="AssetStatus" /></template></Column>
      </DataTable>
    </div>
    <Dialog :visible="!!dialog" modal :header="$t('assets.register')" :style="{ width: '46rem' }" :breakpoints="{ '768px': '96vw' }" @update:visible="v => !v && (dialog = null)">
      <DynamicForm v-if="dialog" :fields="fields" :model="dialog" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = null" /><Button :label="$t('common.save')" :disabled="!dialog?.name || !dialog?.categoryId" @click="save" /></template>
    </Dialog>
  </div>
</template>
