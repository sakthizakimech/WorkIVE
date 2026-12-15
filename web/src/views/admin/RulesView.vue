<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import Textarea from 'primevue/textarea'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import StatusTag from '@/components/StatusTag.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { enumLabel, enumOptions } from '@/resources/options'
import { useNotify } from '@/composables/useNotify'

interface Rule { id: string; code: string; name: string; category: string; expression: string; resultExpression: string | null; description: string | null; priority: number; isActive: boolean }
interface TestResult { isValid: boolean; result: string | null; error: string | null }
const notify = useNotify()
const rules = ref<Rule[]>([])
const category = ref<string | null>(null)
const loading = ref(false)
async function load() {
  loading.value = true
  rules.value = (await notify.attempt(() => http.get<Rule[]>('/config/rules', { category: category.value }))) ?? []
  loading.value = false
}
onMounted(load)
const categories = computed(() => enumOptions('RuleCategory'))

const editor = ref<Model | null>(null)
const fields: FieldDef[] = [
  { key: 'code', required: true }, { key: 'name', required: true }, { key: 'category', type: 'select', options: 'enum:RuleCategory', required: true }, { key: 'priority', type: 'number' },
  { key: 'expression', type: 'code', rows: 4, required: true, hint: 'admin.ruleExpressionHint' }, { key: 'resultExpression', type: 'code', rows: 2, hint: 'admin.ruleResultHint' },
  { key: 'description', type: 'textarea' }, { key: 'isActive', type: 'bool' }
]
const edit = (r?: Rule) => { editor.value = r ? { ...r } : { category: category.value ?? 'Eligibility', priority: 100, isActive: true }; test.value = null }
async function save() {
  const m = editor.value!
  if ((await notify.attempt(() => http.post('/config/rules', { id: m.id ?? null, ...m }), 'common.saved')) !== undefined) { editor.value = null; load() }
}

// Expression tester: variables are entered as JSON and passed through to the evaluator.
const variablesJson = ref('{\n  "employee": { "serviceYears": 3, "grade": "G5", "countryCode": "AE" },\n  "days": 4\n}')
const test = ref<TestResult | null>(null)
async function runTest(expression: string | undefined) {
  if (!expression) return
  let variables: unknown
  try { variables = JSON.parse(variablesJson.value || '{}') } catch { notify.error(new Error('admin.invalidJson')); return }
  test.value = (await notify.attempt(() => http.post<TestResult>('/config/rules/test', { expression, variables }))) ?? null
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.rules')" :subtitle="$t('admin.rulesSubtitle')">
      <Select v-model="category" :options="categories" option-label="label" option-value="value" show-clear :placeholder="$t('fields.category')" class="w-48" @change="load" />
      <Button :label="$t('common.new')" icon="pi pi-plus" @click="edit()" />
    </PageHeader>
    <div class="hcm-card !p-0">
      <DataTable :value="rules" :loading="loading" size="small" striped-rows paginator :rows="25" data-key="id" row-hover class="cursor-pointer" @row-click="e => edit(e.data)">
        <Column field="code" :header="$t('fields.code')" class="font-mono text-xs" />
        <Column field="name" :header="$t('fields.name')" />
        <Column :header="$t('fields.category')"><template #body="{ data }">{{ enumLabel('RuleCategory', data.category) }}</template></Column>
        <Column :header="$t('fields.expression')"><template #body="{ data }"><code class="line-clamp-1 text-xs" dir="ltr">{{ data.expression }}</code></template></Column>
        <Column field="priority" :header="$t('fields.priority')" />
        <Column :header="$t('common.status')"><template #body="{ data }"><StatusTag :value="data.isActive ? 'Active' : 'Inactive'" /></template></Column>
      </DataTable>
    </div>
    <Dialog :visible="!!editor" modal :header="$t('admin.rule')" :style="{ width: '56rem' }" :breakpoints="{ '900px': '96vw' }" @update:visible="v => !v && (editor = null)">
      <div v-if="editor" class="grid gap-4 lg:grid-cols-5">
        <div class="lg:col-span-3"><DynamicForm :fields="fields" :model="editor" /></div>
        <div class="space-y-2 lg:col-span-2">
          <label class="hcm-label">{{ $t('admin.testVariables') }}</label>
          <Textarea v-model="variablesJson" rows="9" class="w-full font-mono text-xs" dir="ltr" />
          <Button :label="$t('admin.testExpression')" icon="pi pi-play" outlined size="small" @click="runTest(editor.expression)" />
          <Message v-if="test" :severity="test.isValid ? 'success' : 'error'" :closable="false">
            <span v-if="test.isValid">{{ $t('admin.result') }}: <code dir="ltr">{{ test.result }}</code></span><span v-else>{{ test.error }}</span>
          </Message>
          <p class="text-xs text-surface-500">{{ $t('admin.ruleTesterHint') }}</p>
        </div>
      </div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="editor = null" /><Button :label="$t('common.save')" :disabled="!editor?.code || !editor?.expression" @click="save" /></template>
    </Dialog>
  </div>
</template>
