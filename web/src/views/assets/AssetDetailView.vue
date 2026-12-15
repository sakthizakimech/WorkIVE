<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import QRCode from 'qrcode'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Skeleton from 'primevue/skeleton'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, fmtMoney } from '@/utils/format'
import { isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
const route = useRoute()
const notify = useNotify()
const session = useSession()
const id = String(route.params.id)
const a = ref<Model | null>(null)
const qr = ref('')
async function load() {
  a.value = (await notify.attempt(() => http.get<Model>(`/assets/${id}`))) ?? null
  if (a.value) qr.value = await QRCode.toDataURL(a.value.qrPayload, { margin: 1, width: 220 })
}
onMounted(load)
interface Action { title: string; path: string; fields: FieldDef[]; model: Model; method?: 'post' | 'put'; danger?: boolean }
const action = ref<Action | null>(null)
const today = isoDate(new Date())
const open = (x: Action) => (action.value = x)
const actions = computed(() => {
  const x = a.value
  if (!x) return []
  const list: (Action & { icon: string; visible: boolean })[] = [
    { title: t('assets.assign'), icon: 'pi pi-user-plus', visible: x.status === 'Available' && session.can(P.Assets.Assign), path: 'assign',
      fields: [{ key: 'employeeId', type: 'employee', required: true, span: 2 }, { key: 'assignedOn', type: 'date', required: true }, { key: 'expectedReturnOn', type: 'date' }, { key: 'signatureFileId', type: 'file', label: 'assets.handoverSignature' }, { key: 'notes', type: 'textarea', span: 2 }],
      model: { assignedOn: today } },
    { title: t('assets.return'), icon: 'pi pi-replay', visible: x.status === 'Assigned' && session.can(P.Assets.Assign), path: 'return',
      fields: [{ key: 'returnedOn', type: 'date', required: true }, { key: 'condition', type: 'select', options: 'enum:AssetCondition', required: true }, { key: 'signatureFileId', type: 'file', label: 'assets.returnSignature' }, { key: 'notes', type: 'textarea', span: 2 }],
      model: { returnedOn: today, condition: x.condition } },
    { title: t('assets.startMaintenance'), icon: 'pi pi-wrench', visible: ['Available', 'Assigned'].includes(x.status) && session.can(P.Assets.Manage), path: 'maintenance',
      fields: [{ key: 'date', type: 'date', required: true }, { key: 'vendor' }, { key: 'description', type: 'textarea', required: true, span: 2 }], model: { action: 'Start', date: today } },
    { title: t('assets.completeMaintenance'), icon: 'pi pi-check-square', visible: x.status === 'InMaintenance' && session.can(P.Assets.Manage), path: 'maintenance',
      fields: [{ key: 'date', type: 'date', required: true }, { key: 'cost', type: 'decimal' }, { key: 'condition', type: 'select', options: 'enum:AssetCondition' }, { key: 'nextDue', type: 'date' }, { key: 'resolution', type: 'textarea', span: 2 }],
      model: { action: 'Complete', date: today, description: '' } },
    { title: t('assets.reportLost'), icon: 'pi pi-question-circle', visible: !['Disposed', 'Lost'].includes(x.status) && session.can(P.Assets.Manage), path: 'lost', danger: true, fields: [{ key: 'date', type: 'date', required: true }], model: { date: today } },
    { title: t('assets.dispose'), icon: 'pi pi-trash', visible: !['Disposed', 'Assigned'].includes(x.status) && session.can(P.Assets.Dispose), path: 'dispose', danger: true,
      fields: [{ key: 'date', type: 'date', required: true }, { key: 'method', type: 'select', options: 'enum:DisposalMethod', required: true }, { key: 'value', type: 'decimal' }], model: { date: today, method: 'Scrapped' } },
    { title: t('common.edit'), icon: 'pi pi-pencil', visible: session.can(P.Assets.Manage) && x.status !== 'Disposed', path: '', method: 'put',
      fields: [{ key: 'name', required: true }, { key: 'serialNumber' }, { key: 'manufacturer' }, { key: 'model' }, { key: 'vendor' }, { key: 'invoiceNumber' }, { key: 'warrantyExpiry', type: 'date' }, { key: 'nextMaintenanceDue', type: 'date' }, { key: 'branchId', type: 'select', options: 'branches' }, { key: 'photoFileId', type: 'file' }],
      model: { name: x.name, serialNumber: x.serialNumber, manufacturer: x.manufacturer, model: x.model, vendor: x.vendor, invoiceNumber: x.invoiceNumber, warrantyExpiry: x.warrantyExpiry, nextMaintenanceDue: x.nextMaintenanceDue, branchId: x.branchId, photoFileId: x.photoFileId, attributesJson: x.attributesJson } }
  ]
  return list.filter(l => l.visible)
})
async function run() {
  const x = action.value!
  const path = x.path ? `/assets/${id}/${x.path}` : `/assets/${id}`
  const body = { ...x.model, assetId: id, id }
  const ok = await notify.attempt(() => (x.method === 'put' ? http.put(path, body) : http.post(path, body)), 'common.saved')
  if (ok !== undefined) { action.value = null; load() }
}
const valid = computed(() => !!action.value && action.value.fields.every(f => !f.required || (action.value!.model[f.key] ?? '') !== ''))
const info = computed(() => {
  const x = a.value!
  return [
    ['fields.category', x.categoryName], ['fields.serialNumber', x.serialNumber], ['fields.manufacturer', x.manufacturer], ['fields.model', x.model], ['fields.vendor', x.vendor],
    ['fields.invoiceNumber', x.invoiceNumber], ['fields.purchaseDate', fmtDate(x.purchaseDate)], ['fields.purchaseCost', fmtMoney(x.purchaseCost, x.currency)],
    ['assets.bookValue', fmtMoney(x.bookValue, x.currency)], ['fields.warrantyExpiry', fmtDate(x.warrantyExpiry)], ['fields.nextMaintenanceDue', fmtDate(x.nextMaintenanceDue)],
    ['assets.assignedTo', x.currentEmployeeName], ['fields.disposedOn', fmtDate(x.disposedOn)]
  ].filter(([, v]) => v)
})
function printLabel() {
  const w = window.open('', '_blank', 'width=400,height=500')
  if (!w || !a.value) return
  w.document.write(`<html><body style="font-family:sans-serif;text-align:center"><img src="${qr.value}" /><h3>${a.value.tag}</h3><p>${a.value.name}</p><script>window.print()<\/script></body></html>`)
  w.document.close()
}
</script>

<template>
  <div>
    <Skeleton v-if="!a" height="16rem" />
    <template v-else>
      <PageHeader :title="a.name" :subtitle="a.tag" back="/assets">
        <StatusTag :value="a.status" enum-name="AssetStatus" />
        <Button v-for="x in actions" :key="x.title" :label="x.title" :icon="x.icon" :severity="x.danger ? 'danger' : undefined" outlined size="small" @click="open({ ...x, model: { ...x.model } })" />
      </PageHeader>
      <div class="grid gap-4 lg:grid-cols-3">
        <div class="hcm-card lg:col-span-2">
          <dl class="grid grid-cols-2 gap-x-6 gap-y-3 text-sm sm:grid-cols-3">
            <div v-for="[k, v] in info" :key="k"><dt class="text-surface-500">{{ $t(k) }}</dt><dd class="font-medium">{{ v }}</dd></div>
            <div><dt class="text-surface-500">{{ $t('fields.condition') }}</dt><dd class="font-medium">{{ $t(`enums.AssetCondition.${a.condition}`) }}</dd></div>
          </dl>
        </div>
        <div class="hcm-card flex flex-col items-center gap-2">
          <img v-if="qr" :src="qr" alt="QR" class="h-44 w-44" />
          <p class="font-mono text-sm" dir="ltr">{{ a.tag }}</p>
          <Button :label="$t('assets.printLabel')" icon="pi pi-print" text size="small" @click="printLabel" />
        </div>
      </div>
      <div class="hcm-card mt-4">
        <h3 class="mb-3 font-semibold">{{ $t('assets.assignments') }}</h3>
        <DataTable :value="a.assignments" size="small">
          <template #empty>{{ $t('common.nothingHere') }}</template>
          <Column field="employeeName" :header="$t('fields.employee')" />
          <Column :header="$t('fields.assignedOn')"><template #body="{ data }">{{ fmtDate(data.assignedOn) }}</template></Column>
          <Column :header="$t('fields.expectedReturnOn')"><template #body="{ data }">{{ fmtDate(data.expectedReturnOn) }}</template></Column>
          <Column :header="$t('fields.returnedOn')"><template #body="{ data }">{{ fmtDate(data.returnedOn) }}</template></Column>
          <Column :header="$t('fields.condition')"><template #body="{ data }">{{ $t(`enums.AssetCondition.${data.conditionOut}`) }}<template v-if="data.conditionIn"> → {{ $t(`enums.AssetCondition.${data.conditionIn}`) }}</template></template></Column>
          <Column field="notes" :header="$t('fields.notes')" />
        </DataTable>
      </div>
      <div class="hcm-card mt-4">
        <h3 class="mb-3 font-semibold">{{ $t('assets.maintenance') }}</h3>
        <DataTable :value="a.maintenance" size="small">
          <template #empty>{{ $t('common.nothingHere') }}</template>
          <Column :header="$t('fields.startedOn')"><template #body="{ data }">{{ fmtDate(data.startedOn) }}</template></Column>
          <Column :header="$t('fields.completedOn')"><template #body="{ data }">{{ fmtDate(data.completedOn) }}</template></Column>
          <Column field="description" :header="$t('fields.description')" />
          <Column field="vendor" :header="$t('fields.vendor')" />
          <Column :header="$t('fields.cost')"><template #body="{ data }">{{ fmtMoney(data.cost, a!.currency) }}</template></Column>
          <Column field="resolution" :header="$t('fields.resolution')" />
        </DataTable>
      </div>
    </template>
    <Dialog :visible="!!action" modal :header="action?.title" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="v => !v && (action = null)">
      <DynamicForm v-if="action" :fields="action.fields" :model="action.model" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="action = null" /><Button :label="$t('common.save')" :severity="action?.danger ? 'danger' : undefined" :disabled="!valid" @click="run" /></template>
    </Dialog>
  </div>
</template>
