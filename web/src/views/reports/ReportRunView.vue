<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Menu from 'primevue/menu'
import Dialog from 'primevue/dialog'
import Skeleton from 'primevue/skeleton'
import PageHeader from '@/components/PageHeader.vue'
import ReportTable from '@/components/ReportTable.vue'
import FieldInput from '@/components/FieldInput.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import LocalizedInput from '@/components/LocalizedInput.vue'
import { http } from '@/api/http'
import type { LocalizedText, ReportResult } from '@/api/types'
import type { FieldDef, FieldType, Model } from '@/resources/types'
import { loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'
import { useI18n } from 'vue-i18n'

interface Param { name: string; label: string; type: string; default: unknown }
interface Detail { id: string; code: string; name: LocalizedText; category: string; datasetCode: string; spec: Model & { parameters: Param[]; chart: Model | null }; visibility: string; isStandard: boolean; canEdit: boolean; sharedWithGroups: string[]; description: string | null }
const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const notify = useNotify()
const session = useSession()
const id = String(route.params.id)
const report = ref<Detail | null>(null)
const result = ref<ReportResult | null>(null)
const params = reactive<Model>({})
const loading = ref(false)
const page = ref(1)
const pageSize = ref(100)
const TYPE: Record<string, FieldType> = { Date: 'date', DateTime: 'datetime', Number: 'decimal', Money: 'decimal', Boolean: 'bool', String: 'text' }
const paramFields = computed<FieldDef[]>(() => (report.value?.spec.parameters ?? []).map(p => ({ key: p.name, label: p.label, type: TYPE[p.type] ?? 'text' })))
onMounted(async () => {
  report.value = (await notify.attempt(() => http.get<Detail>(`/reports/${id}`))) ?? null
  for (const p of report.value?.spec.parameters ?? []) params[p.name] = p.default ?? null
  run()
})
const body = () => ({ parameters: Object.fromEntries(Object.entries(params).filter(([, v]) => v !== null && v !== '')) })
async function run(p = 1, size = pageSize.value) {
  page.value = p; pageSize.value = size; loading.value = true
  result.value = (await notify.attempt(() => http.post<ReportResult>(`/reports/${id}/run`, { ...body(), extraFilters: [], page: p, pageSize: size }))) ?? result.value
  loading.value = false
}
const exportFile = (format: string) => notify.attempt(() => http.download(`/reports/${id}/export`, { method: 'POST', body: { ...body(), format } }))
async function queue(format: string) { if ((await notify.attempt(() => http.post(`/reports/${id}/export-jobs`, { ...body(), format }))) !== undefined) notify.info('reports.exportQueued') }
const exportMenu = ref<InstanceType<typeof Menu> | null>(null)
const exportItems = computed(() => [
  { label: 'Excel', icon: 'pi pi-file-excel', command: () => exportFile('Excel') }, { label: 'CSV', icon: 'pi pi-file', command: () => exportFile('Csv') },
  { label: 'PDF', icon: 'pi pi-file-pdf', command: () => exportFile('Pdf') }, { separator: true },
  { label: t('reports.queueLarge'), icon: 'pi pi-clock', command: () => queue('Excel') }
])

const saveAs = ref<LocalizedText | null>(null)
async function doSaveAs() {
  const newId = await notify.attempt(() => http.post<string>(`/reports/${id}/copy`, { name: saveAs.value }), 'reports.copied')
  if (newId) router.push(`/reports/builder/${newId}`)
}
const visibility = ref<Model | null>(null)
async function saveVisibility() {
  if ((await notify.attempt(() => http.put(`/reports/${id}/visibility`, visibility.value), 'common.saved')) !== undefined) { report.value!.visibility = visibility.value!.visibility; visibility.value = null }
}
const sub = ref<Model | null>(null)
const subFields: FieldDef[] = [
  { key: 'cronExpression', required: true, hint: 'reports.cronHint' }, { key: 'timeZone', type: 'select', options: 'timeZones', required: true },
  { key: 'format', type: 'select', options: 'enum:ExportFormat', required: true }, { key: 'recipients', type: 'tags', required: true, span: 2, hint: 'reports.recipientsHint' }
]
async function saveSub() { if ((await notify.attempt(() => http.post('/reports/subscriptions', { ...sub.value, reportId: id, parameters: body().parameters }), 'reports.subscribed')) !== undefined) sub.value = null }
async function remove() {
  if (!(await notify.ask('common.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/reports/${id}`), 'common.deleted')) !== undefined) router.replace('/reports')
}
const more = ref<InstanceType<typeof Menu> | null>(null)
const moreItems = computed(() => [
  { label: t('reports.saveAs'), icon: 'pi pi-copy', visible: session.can(P.Reports.Build), command: () => (saveAs.value = { en: `${loc(report.value!.name)} (copy)` }) },
  { label: t('common.edit'), icon: 'pi pi-pencil', visible: !!report.value?.canEdit, command: () => router.push(`/reports/builder/${id}`) },
  { label: t('reports.sharing'), icon: 'pi pi-share-alt', visible: !!report.value?.canEdit && !report.value.isStandard, command: () => (visibility.value = { visibility: report.value!.visibility, groups: [...report.value!.sharedWithGroups] }) },
  { label: t('reports.subscribe'), icon: 'pi pi-envelope', visible: session.can(P.Reports.Schedule), command: () => (sub.value = { cronExpression: '0 7 * * 1', timeZone: session.me?.timeZone ?? 'Asia/Dubai', format: 'Excel', recipients: [session.me?.email] }) },
  { label: t('common.delete'), icon: 'pi pi-trash', visible: !!report.value?.canEdit && !report.value.isStandard, command: remove }
])
</script>

<template>
  <div>
    <Skeleton v-if="!report" height="20rem" />
    <template v-else>
      <PageHeader :title="loc(report.name)" :subtitle="report.description ?? report.category" back="/reports">
        <Button v-if="session.can(P.Reports.Export)" :label="$t('common.export')" icon="pi pi-download" outlined @click="e => exportMenu?.toggle(e)" />
        <Menu ref="exportMenu" :model="exportItems" popup />
        <Button icon="pi pi-ellipsis-v" outlined :aria-label="$t('common.actions')" @click="e => more?.toggle(e)" />
        <Menu ref="more" :model="moreItems" popup />
      </PageHeader>
      <div v-if="paramFields.length" class="hcm-card mb-4 flex flex-wrap items-end gap-3">
        <div v-for="f in paramFields" :key="f.key" class="w-52"><label class="hcm-label">{{ f.label }}</label><FieldInput v-model="params[f.key]" :field="f" /></div>
        <Button :label="$t('reports.run')" icon="pi pi-play" @click="run()" />
      </div>
      <div class="hcm-card">
        <p v-if="result" class="mb-2 text-xs text-surface-500">{{ $t('reports.rowCount', { count: result.totalRows }) }}</p>
        <ReportTable v-if="result" :result="result" :chart="report.spec.chart as never" :loading="loading" @page="(p, s) => run(p, s)" />
        <Skeleton v-else height="12rem" />
      </div>
    </template>
    <Dialog :visible="!!saveAs" modal :header="$t('reports.saveAs')" :style="{ width: '28rem' }" @update:visible="v => !v && (saveAs = null)">
      <LocalizedInput v-if="saveAs" v-model="saveAs" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="saveAs = null" /><Button :label="$t('common.save')" @click="doSaveAs" /></template>
    </Dialog>
    <Dialog :visible="!!visibility" modal :header="$t('reports.sharing')" :style="{ width: '30rem' }" @update:visible="v => !v && (visibility = null)">
      <DynamicForm v-if="visibility" :fields="[{ key: 'visibility', type: 'select', options: 'enum:ReportVisibility', required: true }, { key: 'groups', type: 'multiselect', options: 'userGroupCodes', showWhen: m => m.visibility === 'Shared', span: 2 }]" :model="visibility" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="visibility = null" /><Button :label="$t('common.save')" @click="saveVisibility" /></template>
    </Dialog>
    <Dialog :visible="!!sub" modal :header="$t('reports.subscribe')" :style="{ width: '32rem' }" @update:visible="v => !v && (sub = null)">
      <DynamicForm v-if="sub" :fields="subFields" :model="sub" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="sub = null" /><Button :label="$t('common.save')" :disabled="!sub?.cronExpression || !sub?.recipients?.length" @click="saveSub" /></template>
    </Dialog>
  </div>
</template>
