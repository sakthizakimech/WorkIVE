<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import InputNumber from 'primevue/inputnumber'
import InputText from 'primevue/inputtext'
import Tag from 'primevue/tag'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { resolveOptions, type Option } from '@/resources/options'
import { fmtMoney } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Line { componentCode: string | null; defaultAmount: number | null; formula: string | null }
interface Structure { id: string; code: string; name: string; legalEntityId: string | null; gradeId: string | null; currency: string; isActive: boolean; lines: Line[] }
const notify = useNotify()
const items = ref<Structure[]>([])
const components = ref<Option[]>([])
const load = async () => (items.value = (await notify.attempt(() => http.get<Structure[]>('/payroll/structures'))) ?? [])
onMounted(async () => { load(); components.value = await resolveOptions('payComponents').catch(() => []) })
const editing = ref<{ model: Model; lines: Line[] } | null>(null)
const fields: FieldDef[] = [
  { key: 'code', required: true }, { key: 'name', required: true }, { key: 'legalEntityId', type: 'select', options: 'legalEntities' }, { key: 'gradeId', type: 'select', options: 'grades' },
  { key: 'currency', type: 'select', options: 'currencies', required: true }, { key: 'isActive', type: 'bool' }
]
function edit(s?: Structure) {
  editing.value = s
    ? { model: { id: s.id, code: s.code, name: s.name, legalEntityId: s.legalEntityId, gradeId: s.gradeId, currency: s.currency, isActive: s.isActive }, lines: s.lines.map(l => ({ ...l })) }
    : { model: { currency: 'AED', isActive: true }, lines: [{ componentCode: 'BASIC', defaultAmount: null, formula: 'GROSS * 0.6' }, { componentCode: 'HRA', defaultAmount: null, formula: 'GROSS * 0.25' }] }
}
async function save() {
  const e = editing.value!
  const ok = await notify.attempt(() => http.post('/payroll/structures', { id: null, ...e.model, lines: e.lines.filter(l => l.componentCode) }), 'common.saved')
  if (ok !== undefined) { editing.value = null; load() }
}
const previewFor = ref<Structure | null>(null)
const gross = ref<number | null>(15000)
const preview = ref<{ componentCode: string; name: string; type: string; amount: number }[]>([])
async function runPreview() {
  preview.value = (await notify.attempt(() => http.get<typeof preview.value>(`/payroll/structures/${previewFor.value!.id}/preview`, { gross: gross.value }))) ?? []
}
const compName = (code: string | null) => components.value.find(c => c.value === code)?.label ?? code
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.salaryStructures')" :subtitle="$t('payroll.structuresSubtitle')"><Button :label="$t('common.new')" icon="pi pi-plus" @click="edit()" /></PageHeader>
    <EmptyState v-if="!items.length" icon="pi pi-sitemap" :title="$t('payroll.noStructures')" />
    <div class="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
      <div v-for="s in items" :key="s.id" class="hcm-card">
        <div class="mb-2 flex items-start justify-between">
          <div><p class="font-semibold">{{ s.name }}</p><p class="text-xs text-surface-500">{{ s.code }} · {{ s.currency }}</p></div>
          <Tag v-if="!s.isActive" :value="$t('common.inactive')" severity="secondary" />
        </div>
        <ul class="mb-3 space-y-1 text-sm">
          <li v-for="l in s.lines" :key="l.componentCode!" class="flex justify-between gap-2"><span>{{ compName(l.componentCode) }}</span><span class="font-mono text-xs text-surface-500" dir="ltr">{{ l.formula ?? fmtMoney(l.defaultAmount, s.currency) }}</span></li>
        </ul>
        <div class="flex gap-2"><Button :label="$t('common.edit')" icon="pi pi-pencil" size="small" outlined @click="edit(s)" /><Button :label="$t('payroll.preview')" icon="pi pi-eye" size="small" text @click="previewFor = s; preview = []; runPreview()" /></div>
      </div>
    </div>
    <Dialog :visible="!!editing" modal :header="$t('payroll.salaryStructure')" :style="{ width: '46rem' }" :breakpoints="{ '768px': '96vw' }" @update:visible="v => !v && (editing = null)">
      <template v-if="editing">
        <DynamicForm :fields="fields" :model="editing.model" />
        <h4 class="mb-2 mt-4 text-sm font-semibold">{{ $t('payroll.lines') }}</h4>
        <p class="mb-2 text-xs text-surface-500">{{ $t('payroll.linesHint') }}</p>
        <div v-for="(l, i) in editing.lines" :key="i" class="mb-2 flex gap-2">
          <Select v-model="l.componentCode" :options="components" option-label="label" option-value="value" filter class="min-w-0 flex-1" />
          <InputNumber v-model="l.defaultAmount" :placeholder="$t('fields.amount')" :min="0" class="w-32" input-class="w-full" />
          <InputText v-model="l.formula" :placeholder="$t('fields.formula')" class="w-48 font-mono" dir="ltr" />
          <Button icon="pi pi-times" text rounded severity="secondary" :aria-label="$t('common.delete')" @click="editing.lines.splice(i, 1)" />
        </div>
        <Button :label="$t('payroll.addComponent')" icon="pi pi-plus" text size="small" @click="editing.lines.push({ componentCode: null, defaultAmount: null, formula: null })" />
      </template>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="editing = null" /><Button :label="$t('common.save')" :disabled="!editing?.model.code || !editing?.model.name" @click="save" /></template>
    </Dialog>
    <Dialog :visible="!!previewFor" modal :header="`${$t('payroll.preview')} — ${previewFor?.name}`" :style="{ width: '32rem' }" @update:visible="v => !v && (previewFor = null)">
      <div class="mb-3 flex gap-2"><InputNumber v-model="gross" :min="0" class="flex-1" input-class="w-full" /><Button :label="$t('payroll.evaluate')" @click="runPreview" /></div>
      <DataTable :value="preview" size="small">
        <Column field="name" :header="$t('fields.component')" />
        <Column :header="$t('fields.type')"><template #body="{ data }">{{ $t(`enums.PayComponentType.${data.type}`) }}</template></Column>
        <Column :header="$t('fields.amount')"><template #body="{ data }">{{ fmtMoney(data.amount, previewFor?.currency) }}</template></Column>
      </DataTable>
    </Dialog>
  </div>
</template>
