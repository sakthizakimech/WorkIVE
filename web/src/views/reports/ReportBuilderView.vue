<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Select from 'primevue/select'
import MultiSelect from 'primevue/multiselect'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import Checkbox from 'primevue/checkbox'
import Message from 'primevue/message'
import Accordion from 'primevue/accordion'
import AccordionPanel from 'primevue/accordionpanel'
import AccordionHeader from 'primevue/accordionheader'
import AccordionContent from 'primevue/accordioncontent'
import PageHeader from '@/components/PageHeader.vue'
import ReportTable from '@/components/ReportTable.vue'
import LocalizedInput from '@/components/LocalizedInput.vue'
import { http } from '@/api/http'
import type { LocalizedText, ReportResult } from '@/api/types'
import { enumOptions } from '@/resources/options'
import { useNotify } from '@/composables/useNotify'
import { useI18n } from 'vue-i18n'

interface DField { name: string; label: string; type: string; groupable: boolean; masked: boolean; lookup: string | null }
interface Dataset { code: string; name: string; module: string; fields: DField[]; defaultDateField: string | null }
interface Col { field: string; label: string | null; aggregate: string; format: string | null }
interface Filter { field: string; op: string; value: unknown; value2: unknown }
interface Calc { name: string; label: string; expression: string; type: string }
interface Param { name: string; label: string; type: string; default: unknown }
interface Spec { columns: Col[]; filters: Filter[]; groupBy: string[]; sort: { field: string; descending: boolean }[]; calculated: Calc[]; pivot: null; chart: { type: string; x: string | null; y: string[]; series: string | null } | null; parameters: Param[]; limit: number | null }
const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const notify = useNotify()
const id = computed(() => (route.params.id ? String(route.params.id) : null))
const datasets = ref<Dataset[]>([])
const datasetCode = ref<string | null>(null)
const dataset = computed(() => datasets.value.find(d => d.code === datasetCode.value) ?? null)
const name = ref<LocalizedText>({ en: '' })
const code = ref('')
const category = ref('Custom')
const description = ref('')
const spec = ref<Spec>({ columns: [], filters: [], groupBy: [], sort: [], calculated: [], pivot: null, chart: null, parameters: [], limit: null })
const result = ref<ReportResult | null>(null)
const previewing = ref(false)
const fieldOptions = computed(() => [...(dataset.value?.fields ?? []).map(f => ({ value: f.name, label: f.label + (f.masked ? ' 🔒' : '') })), ...spec.value.calculated.filter(c => c.name).map(c => ({ value: c.name, label: `ƒ ${c.label || c.name}` }))])
const groupable = computed(() => (dataset.value?.fields ?? []).filter(f => f.groupable).map(f => ({ value: f.name, label: f.label })))
const outputKeys = computed(() => spec.value.columns.map(c => ({ value: c.field, label: c.label || fieldOptions.value.find(f => f.value === c.field)?.label || c.field })))
const AGG = enumOptions('Aggregate')
const OPS = ['Eq', 'Neq', 'Gt', 'Gte', 'Lt', 'Lte', 'In', 'NotIn', 'Contains', 'StartsWith', 'Between', 'IsNull', 'NotNull', 'InLastDays', 'InNextDays', 'ThisMonth', 'ThisYear'].map(v => ({ value: v, label: t(`reports.op.${v}`) }))
const noValue = ['IsNull', 'NotNull', 'ThisMonth', 'ThisYear']
const TYPES = ['String', 'Number', 'Money', 'Date', 'DateTime', 'Boolean']
const CHARTS = ['bar', 'line', 'pie', 'doughnut']

onMounted(async () => {
  datasets.value = (await notify.attempt(() => http.get<Dataset[]>('/reports/datasets'))) ?? []
  if (id.value) {
    const r = await notify.attempt(() => http.get<{ code: string; name: LocalizedText; category: string; datasetCode: string; spec: Partial<Spec>; description: string | null }>(`/reports/${id.value}`))
    if (r) {
      datasetCode.value = r.datasetCode; name.value = r.name; code.value = r.code; category.value = r.category; description.value = r.description ?? ''
      spec.value = { ...spec.value, ...r.spec, filters: r.spec.filters ?? [], groupBy: r.spec.groupBy ?? [], sort: r.spec.sort ?? [], calculated: r.spec.calculated ?? [], parameters: r.spec.parameters ?? [], chart: r.spec.chart ?? null, columns: r.spec.columns ?? [] } as Spec
      preview()
    }
  }
})
watch(datasetCode, (n, o) => { if (o && n !== o) { spec.value.columns = []; spec.value.filters = []; spec.value.groupBy = []; spec.value.sort = []; result.value = null } })
function addColumn(field?: string) { spec.value.columns.push({ field: field ?? dataset.value?.fields[0]?.name ?? '', label: null, aggregate: 'None', format: null }) }
const move = <T,>(list: T[], i: number, d: number) => { const j = i + d; if (j >= 0 && j < list.length) [list[i], list[j]] = [list[j], list[i]] }
const cleanSpec = () => ({ ...spec.value, columns: spec.value.columns.filter(c => c.field), filters: spec.value.filters.filter(f => f.field), calculated: spec.value.calculated.filter(c => c.name && c.expression), chart: spec.value.chart?.x ? spec.value.chart : null })
async function preview() {
  if (!datasetCode.value || !spec.value.columns.length) return
  previewing.value = true
  const params = Object.fromEntries(spec.value.parameters.filter(p => p.name).map(p => [p.name, p.default ?? null]))
  result.value = (await notify.attempt(() => http.post<ReportResult>('/reports/preview', { datasetCode: datasetCode.value, spec: cleanSpec(), parameters: params, pageSize: 100 }))) ?? null
  previewing.value = false
}
async function save() {
  const c = code.value || (name.value.en ?? '').toUpperCase().replace(/[^A-Z0-9]+/g, '_').slice(0, 40)
  const newId = await notify.attempt(() => http.post<string>('/reports', { id: id.value, code: c, name: name.value, category: category.value, datasetCode: datasetCode.value, spec: cleanSpec(), description: description.value || null }), 'common.saved')
  if (newId) router.replace(`/reports/${newId}`)
}
const fieldType = (f: string) => dataset.value?.fields.find(x => x.name === f)?.type ?? 'String'
</script>

<template>
  <div>
    <PageHeader :title="id ? $t('reports.editReport') : $t('reports.newReport')" :back="id ? `/reports/${id}` : '/reports'">
      <Button :label="$t('reports.preview')" icon="pi pi-eye" outlined :loading="previewing" :disabled="!spec.columns.length" @click="preview" />
      <Button :label="$t('common.save')" icon="pi pi-check" :disabled="!datasetCode || !spec.columns.length || !name.en" @click="save" />
    </PageHeader>
    <div class="grid gap-4 xl:grid-cols-5">
      <div class="space-y-4 xl:col-span-2">
        <div class="hcm-card space-y-3">
          <div><label class="hcm-label">{{ $t('fields.name') }} *</label><LocalizedInput v-model="name" /></div>
          <div class="grid grid-cols-2 gap-3">
            <div><label class="hcm-label">{{ $t('fields.code') }}</label><InputText v-model="code" class="w-full" :placeholder="$t('hints.autoNumber')" /></div>
            <div><label class="hcm-label">{{ $t('fields.category') }}</label><InputText v-model="category" class="w-full" /></div>
          </div>
          <div><label class="hcm-label">{{ $t('fields.description') }}</label><InputText v-model="description" class="w-full" /></div>
          <div><label class="hcm-label">{{ $t('fields.dataset') }} *</label><Select v-model="datasetCode" :options="datasets" option-label="name" option-value="code" filter class="w-full" :disabled="!!id" /></div>
        </div>
        <Accordion v-if="dataset" multiple :value="['cols']">
          <AccordionPanel value="cols">
            <AccordionHeader>{{ $t('reports.columns') }} ({{ spec.columns.length }})</AccordionHeader>
            <AccordionContent>
              <div v-for="(c, i) in spec.columns" :key="i" class="mb-2 flex flex-wrap items-center gap-1">
                <Select v-model="c.field" :options="fieldOptions" option-label="label" option-value="value" filter class="min-w-0 flex-1" />
                <Select v-model="c.aggregate" :options="AGG" option-label="label" option-value="value" class="w-32" />
                <InputText v-model="c.label" :placeholder="$t('fields.label')" class="w-28" />
                <Button icon="pi pi-arrow-up" text rounded size="small" :aria-label="$t('common.previous')" @click="move(spec.columns, i, -1)" />
                <Button icon="pi pi-times" text rounded size="small" severity="secondary" :aria-label="$t('common.delete')" @click="spec.columns.splice(i, 1)" />
              </div>
              <Button :label="$t('reports.addColumn')" icon="pi pi-plus" text size="small" @click="addColumn()" />
              <details class="mt-2 text-sm"><summary class="cursor-pointer text-surface-500">{{ $t('reports.quickAdd') }}</summary>
                <div class="mt-2 flex flex-wrap gap-1"><Button v-for="f in dataset.fields" :key="f.name" :label="f.label" size="small" outlined class="!px-2 !py-0.5 !text-xs" @click="addColumn(f.name)" /></div>
              </details>
            </AccordionContent>
          </AccordionPanel>
          <AccordionPanel value="filters">
            <AccordionHeader>{{ $t('reports.filters') }} ({{ spec.filters.length }})</AccordionHeader>
            <AccordionContent>
              <div v-for="(f, i) in spec.filters" :key="i" class="mb-2 flex flex-wrap items-center gap-1">
                <Select v-model="f.field" :options="fieldOptions" option-label="label" option-value="value" filter class="min-w-0 flex-1" />
                <Select v-model="f.op" :options="OPS" option-label="label" option-value="value" class="w-36" />
                <template v-if="!noValue.includes(f.op)">
                  <InputText v-model="f.value as string" class="w-28" :placeholder="fieldType(f.field) === 'Date' ? 'YYYY-MM-DD / @param' : t('fields.value')" />
                  <InputText v-if="f.op === 'Between'" v-model="f.value2 as string" class="w-28" />
                </template>
                <Button icon="pi pi-times" text rounded size="small" severity="secondary" :aria-label="$t('common.delete')" @click="spec.filters.splice(i, 1)" />
              </div>
              <Button :label="$t('reports.addFilter')" icon="pi pi-plus" text size="small" @click="spec.filters.push({ field: '', op: 'Eq', value: null, value2: null })" />
              <p class="text-xs text-surface-500">{{ $t('reports.filterHint') }}</p>
            </AccordionContent>
          </AccordionPanel>
          <AccordionPanel value="group">
            <AccordionHeader>{{ $t('reports.groupSort') }}</AccordionHeader>
            <AccordionContent class="space-y-3">
              <div><label class="hcm-label">{{ $t('reports.groupBy') }}</label><MultiSelect v-model="spec.groupBy" :options="groupable" option-label="label" option-value="value" display="chip" class="w-full" /></div>
              <div v-for="(s, i) in spec.sort" :key="i" class="flex items-center gap-2">
                <Select v-model="s.field" :options="fieldOptions" option-label="label" option-value="value" class="flex-1" />
                <label class="flex items-center gap-1 text-sm"><Checkbox v-model="s.descending" binary />{{ $t('reports.descending') }}</label>
                <Button icon="pi pi-times" text rounded size="small" severity="secondary" :aria-label="$t('common.delete')" @click="spec.sort.splice(i, 1)" />
              </div>
              <Button :label="$t('reports.addSort')" icon="pi pi-plus" text size="small" @click="spec.sort.push({ field: '', descending: false })" />
              <div><label class="hcm-label">{{ $t('reports.limit') }}</label><InputNumber v-model="spec.limit" :min="1" class="w-32" input-class="w-full" /></div>
            </AccordionContent>
          </AccordionPanel>
          <AccordionPanel value="calc">
            <AccordionHeader>{{ $t('reports.calculated') }} ({{ spec.calculated.length }})</AccordionHeader>
            <AccordionContent>
              <div v-for="(c, i) in spec.calculated" :key="i" class="mb-3 grid grid-cols-2 gap-1">
                <InputText v-model="c.name" :placeholder="$t('fields.code')" /><InputText v-model="c.label" :placeholder="$t('fields.label')" />
                <InputText v-model="c.expression" class="col-span-2 font-mono text-sm" dir="ltr" placeholder="netPay / paidDays" />
                <Select v-model="c.type" :options="TYPES" /><Button icon="pi pi-times" text severity="secondary" :aria-label="$t('common.delete')" @click="spec.calculated.splice(i, 1)" />
              </div>
              <Button :label="$t('reports.addCalculated')" icon="pi pi-plus" text size="small" @click="spec.calculated.push({ name: '', label: '', expression: '', type: 'Number' })" />
            </AccordionContent>
          </AccordionPanel>
          <AccordionPanel value="params">
            <AccordionHeader>{{ $t('reports.parameters') }} ({{ spec.parameters.length }})</AccordionHeader>
            <AccordionContent>
              <div v-for="(p, i) in spec.parameters" :key="i" class="mb-2 flex flex-wrap gap-1">
                <InputText v-model="p.name" :placeholder="$t('fields.code')" class="w-28" /><InputText v-model="p.label" :placeholder="$t('fields.label')" class="flex-1" />
                <Select v-model="p.type" :options="TYPES" class="w-28" /><InputText v-model="p.default as string" :placeholder="$t('reports.default')" class="w-28" />
                <Button icon="pi pi-times" text rounded size="small" severity="secondary" :aria-label="$t('common.delete')" @click="spec.parameters.splice(i, 1)" />
              </div>
              <Button :label="$t('reports.addParameter')" icon="pi pi-plus" text size="small" @click="spec.parameters.push({ name: '', label: '', type: 'Date', default: null })" />
            </AccordionContent>
          </AccordionPanel>
          <AccordionPanel value="chart">
            <AccordionHeader>{{ $t('reports.chart') }}</AccordionHeader>
            <AccordionContent class="space-y-2">
              <label class="flex items-center gap-2 text-sm"><Checkbox :model-value="!!spec.chart" binary @update:model-value="v => (spec.chart = v ? { type: 'bar', x: null, y: [], series: null } : null)" />{{ $t('reports.showChart') }}</label>
              <template v-if="spec.chart">
                <Select v-model="spec.chart.type" :options="CHARTS" class="w-full" />
                <div><label class="hcm-label">{{ $t('reports.xAxis') }}</label><Select v-model="spec.chart.x" :options="outputKeys" option-label="label" option-value="value" class="w-full" /></div>
                <div><label class="hcm-label">{{ $t('reports.yAxis') }}</label><MultiSelect v-model="spec.chart.y" :options="outputKeys" option-label="label" option-value="value" display="chip" class="w-full" /></div>
              </template>
            </AccordionContent>
          </AccordionPanel>
        </Accordion>
      </div>
      <div class="hcm-card xl:col-span-3">
        <Message v-if="!dataset" severity="secondary" :closable="false">{{ $t('reports.pickDataset') }}</Message>
        <Message v-else-if="!result" severity="secondary" :closable="false">{{ $t('reports.previewHint') }}</Message>
        <ReportTable v-else :result="result" :chart="spec.chart?.x ? spec.chart : null" :loading="previewing" />
      </div>
    </div>
  </div>
</template>
