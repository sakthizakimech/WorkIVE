<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import InputNumber from 'primevue/inputnumber'
import ToggleSwitch from 'primevue/toggleswitch'
import Message from 'primevue/message'
import Skeleton from 'primevue/skeleton'
import PageHeader from '@/components/PageHeader.vue'
import DashboardGrid from '@/components/dashboard/DashboardGrid.vue'
import LocalizedInput from '@/components/LocalizedInput.vue'
import FieldInput from '@/components/FieldInput.vue'
import { http, ApiError } from '@/api/http'
import type { Dashboard, LocalizedText, Widget } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { resolveOptions, type Option } from '@/resources/options'
import { loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

interface Source { code: string; name: string; category: string; suggestedTypes: string[] }
const route = useRoute()
const router = useRouter()
const notify = useNotify()
const session = useSession()
const code = computed(() => String(route.params.code))
const dash = ref<Dashboard | null>(null)
const editing = ref(route.query.edit === '1')
const publishMode = ref(route.query.publish === '1' && session.can(P.Dashboards.Publish))
const filters = reactive<Model>({ legalEntityId: null, branchId: null, departmentId: null })
const globalFilters = computed(() => Object.fromEntries(Object.entries(filters).filter(([, v]) => v)))
const filterFields: FieldDef[] = [{ key: 'legalEntityId', type: 'select', options: 'legalEntities' }, { key: 'branchId', type: 'select', options: 'branches' }, { key: 'departmentId', type: 'select', options: 'departments' }]
async function load() {
  try { dash.value = await http.get<Dashboard>(`/dashboards/${code.value}`) }
  catch (e) {
    if (e instanceof ApiError && e.status === 404 && route.query.new) dash.value = { id: '', code: code.value, name: { en: code.value }, isPersonal: true, isPublished: false, isSystem: false, audience: [], priority: 0, globalFilters: null, widgets: [] }
    else notify.error(e)
  }
  if (dash.value?.globalFilters && typeof dash.value.globalFilters === 'object') Object.assign(filters, dash.value.globalFilters)
}
onMounted(load)
watch(code, load)

// ---- Editing ----
const sources = ref<Source[]>([])
const reportDatasets = ref<Option[]>([])
watch(editing, async on => {
  if (on && !sources.value.length) {
    sources.value = await http.get<Source[]>('/dashboards/sources').catch(() => [])
    reportDatasets.value = await http.get<{ code: string; name: string }[]>('/reports/datasets').then(r => r.map(d => ({ value: d.code, label: d.name }))).catch(() => [])
  }
}, { immediate: true })
const TYPES = ['Kpi', 'Gauge', 'Line', 'Bar', 'Pie', 'Donut', 'Table', 'List', 'QuickActions', 'Announcements']
const draft = ref<(Widget & { source: string; spec?: string }) | null>(null)
const sourceOptions = computed(() => sources.value.map(s => ({ value: `metric:${s.code}`, label: `${s.category} · ${s.name}` })))
function addWidget() {
  draft.value = { id: crypto.randomUUID(), type: 'Kpi', title: { en: '' }, datasetCode: null, config: {}, x: 0, y: 999, w: 3, h: 2, source: 'metric' }
}
function editWidget(w: Widget) {
  const isReport = w.datasetCode?.startsWith('report:')
  draft.value = { ...w, source: isReport ? 'report' : 'metric', spec: isReport ? JSON.stringify((w.config as Model)?.spec ?? {}, null, 2) : undefined }
}
function onSourcePicked(v: string) {
  const s = sources.value.find(x => `metric:${x.code}` === v)
  if (s && draft.value) { if (!loc(draft.value.title)) draft.value.title = { en: s.name }; if (s.suggestedTypes[0]) draft.value.type = s.suggestedTypes[0] }
}
function commitWidget() {
  const d = draft.value!
  let config = d.config ?? {}
  if (d.source === 'report') {
    try { config = { ...config, spec: JSON.parse(d.spec || '{}') } } catch { notify.error(new Error('dashboard.invalidSpec')); return }
  }
  const w: Widget = { id: d.id, type: d.type, title: d.title, datasetCode: d.datasetCode, config, x: d.x, y: d.y, w: d.w, h: d.h }
  const list = dash.value!.widgets
  const i = list.findIndex(x => x.id === w.id)
  if (i >= 0) list[i] = w; else list.push(w)
  draft.value = null
}
function move(w: Widget, dir: -1 | 1) {
  const list = dash.value!.widgets, i = list.indexOf(w), j = i + dir
  if (j < 0 || j >= list.length) return
  ;[list[i], list[j]] = [list[j], list[i]]
}
const widgetInputs = () => dash.value!.widgets.map((w, i) => ({ type: w.type, title: w.title, datasetCode: w.datasetCode, config: w.config ?? {}, x: 0, y: i, w: w.w, h: w.h }))
const name = ref<LocalizedText>({ en: '' })
const audience = ref<string[]>([])
const priority = ref(0)
const publishNow = ref(true)
const groupOptions = ref<Option[]>([])
watch(dash, d => { if (d) { name.value = { ...d.name }; audience.value = [...d.audience]; priority.value = d.priority } })
watch(publishMode, async on => { if (on && !groupOptions.value.length) groupOptions.value = await resolveOptions('userGroupCodes').catch(() => []) }, { immediate: true })
async function save() {
  const body = { code: code.value, name: name.value, widgets: widgetInputs(), globalFilters: globalFilters.value }
  const ok = publishMode.value
    ? await notify.attempt(() => http.put(`/dashboards/${code.value}/published`, { ...body, audience: audience.value, priority: priority.value, publish: publishNow.value }), 'dashboard.published')
    : await notify.attempt(() => http.put(`/dashboards/${code.value}/mine`, body), 'dashboard.saved')
  if (ok !== undefined) { editing.value = false; router.replace({ query: {} }); load() }
}
async function reset() {
  if (!(await notify.ask('dashboard.confirmReset'))) return
  if ((await notify.attempt(() => http.delete(`/dashboards/${code.value}/mine`), 'dashboard.resetDone')) !== undefined) load()
}
function removeWidget(w: Widget) { dash.value!.widgets = dash.value!.widgets.filter(x => x.id !== w.id) }
</script>

<template>
  <div>
    <Skeleton v-if="!dash" height="20rem" />
    <template v-else>
      <PageHeader :title="loc(dash.name)" back="/dashboards">
        <template v-if="!editing">
          <Button v-if="session.can(P.Dashboards.Customize)" :label="$t('dashboard.customize')" icon="pi pi-pencil" outlined @click="editing = true" />
          <Button v-if="dash.isPersonal" :label="$t('dashboard.reset')" icon="pi pi-undo" text @click="reset" />
        </template>
        <template v-else>
          <label v-if="session.can(P.Dashboards.Publish)" class="flex items-center gap-2 text-sm"><ToggleSwitch v-model="publishMode" />{{ $t('dashboard.editPublished') }}</label>
          <Button :label="$t('dashboard.addWidget')" icon="pi pi-plus" outlined @click="addWidget" />
          <Button :label="$t('common.cancel')" text severity="secondary" @click="editing = false; router.replace({ query: {} }); load()" />
          <Button :label="publishMode ? $t('dashboard.publish') : $t('common.save')" icon="pi pi-check" @click="save" />
        </template>
      </PageHeader>
      <div class="mb-4 flex flex-wrap gap-2">
        <FieldInput v-for="f in filterFields" :key="f.key" v-model="filters[f.key]" :field="{ ...f, placeholder: $t(`fields.${f.key}`) }" class="!w-52" />
      </div>
      <div v-if="editing" class="hcm-card mb-4 space-y-3">
        <div class="grid gap-3 md:grid-cols-2"><div><label class="hcm-label">{{ $t('fields.name') }}</label><LocalizedInput v-model="name" /></div>
          <template v-if="publishMode">
            <div><label class="hcm-label">{{ $t('dashboard.audience') }}</label><FieldInput v-model="audience" :field="{ key: 'audience', type: 'multiselect', options: groupOptions }" /><small class="text-surface-500">{{ $t('dashboard.audienceHint') }}</small></div>
            <div><label class="hcm-label">{{ $t('dashboard.priorityLabel') }}</label><InputNumber v-model="priority" class="w-full" input-class="w-full" /></div>
            <label class="flex items-center gap-2 self-end text-sm"><ToggleSwitch v-model="publishNow" />{{ $t('dashboard.publishNow') }}</label>
          </template>
        </div>
        <Message severity="secondary" :closable="false">{{ $t('dashboard.editHint') }}</Message>
        <div class="flex flex-wrap gap-2">
          <span v-for="w in dash.widgets" :key="w.id" class="flex items-center gap-1 rounded-full border border-surface-200 py-1 pe-1 ps-3 text-xs dark:border-surface-700">
            {{ loc(w.title) || w.type }}
            <Button icon="pi pi-angle-left" text rounded size="small" class="!h-6 !w-6 rtl:rotate-180" :aria-label="$t('common.previous')" @click="move(w, -1)" />
            <Button icon="pi pi-angle-right" text rounded size="small" class="!h-6 !w-6 rtl:rotate-180" :aria-label="$t('common.next')" @click="move(w, 1)" />
            <Button icon="pi pi-cog" text rounded size="small" class="!h-6 !w-6" :aria-label="$t('common.edit')" @click="editWidget(w)" />
          </span>
        </div>
      </div>
      <DashboardGrid :widgets="dash.widgets" :global-filters="globalFilters" :editing="editing" @remove="removeWidget" />
      <p v-if="!dash.widgets.length" class="py-12 text-center text-surface-500">{{ $t('dashboard.empty') }}</p>
    </template>
    <Dialog :visible="!!draft" modal :header="$t('dashboard.widget')" :style="{ width: '40rem' }" :breakpoints="{ '768px': '96vw' }" @update:visible="v => !v && (draft = null)">
      <div v-if="draft" class="grid gap-3 md:grid-cols-2">
        <div class="md:col-span-2"><label class="hcm-label">{{ $t('fields.title') }}</label><LocalizedInput v-model="draft.title" /></div>
        <div><label class="hcm-label">{{ $t('dashboard.sourceKind') }}</label><Select v-model="draft.source" :options="[{ value: 'metric', label: $t('dashboard.metric') }, { value: 'report', label: $t('dashboard.reportQuery') }]" option-label="label" option-value="value" class="w-full" @update:model-value="draft.datasetCode = null" /></div>
        <div><label class="hcm-label">{{ $t('fields.type') }}</label><Select v-model="draft.type" :options="TYPES" class="w-full" /></div>
        <div v-if="draft.source === 'metric'" class="md:col-span-2"><label class="hcm-label">{{ $t('dashboard.metric') }}</label><Select v-model="draft.datasetCode" :options="sourceOptions" option-label="label" option-value="value" filter class="w-full" @update:model-value="onSourcePicked" /></div>
        <template v-else>
          <div class="md:col-span-2"><label class="hcm-label">{{ $t('fields.dataset') }}</label><Select :model-value="draft.datasetCode?.slice(7)" :options="reportDatasets" option-label="label" option-value="value" filter class="w-full" @update:model-value="v => (draft!.datasetCode = `report:${v}`)" /></div>
          <div class="md:col-span-2"><label class="hcm-label">{{ $t('dashboard.spec') }}</label><textarea v-model="draft.spec" rows="6" class="w-full rounded border border-surface-300 bg-transparent p-2 font-mono text-xs dark:border-surface-600" dir="ltr" placeholder='{"columns":[{"field":"departmentName"},{"field":"employeeId","aggregate":"Count"}],"groupBy":["departmentName"]}' /></div>
        </template>
        <div><label class="hcm-label">{{ $t('dashboard.width') }}</label><InputNumber v-model="draft.w" :min="2" :max="12" show-buttons class="w-full" input-class="w-full" /></div>
        <div><label class="hcm-label">{{ $t('dashboard.height') }}</label><InputNumber v-model="draft.h" :min="1" :max="6" show-buttons class="w-full" input-class="w-full" /></div>
      </div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="draft = null" /><Button :label="$t('common.ok')" :disabled="!draft?.datasetCode && !['QuickActions', 'Announcements'].includes(draft?.type ?? '')" @click="commitWidget" /></template>
    </Dialog>
  </div>
</template>
