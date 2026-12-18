<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Stepper from 'primevue/stepper'
import StepList from 'primevue/steplist'
import Step from 'primevue/step'
import Message from 'primevue/message'
import Dialog from 'primevue/dialog'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import SalaryLines, { type SalaryLine } from '@/components/SalaryLines.vue'
import { http, ApiError } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { isoDate } from '@/utils/format'
import { dimensionFieldDefs, withDimensions } from '@/resources/employeeForms'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'

const router = useRouter()
const notify = useNotify()
const step = ref('1')
const errors = ref<Record<string, string>>({})
const m = ref<Model>({ legalEntityId: useSession().company, hireDate: isoDate(new Date()), gender: 'Unspecified', employmentType: 'FullTime', contractType: 'Unlimited', probationMonths: 6, noticePeriodDays: 30, weeklyHours: 40, currency: 'AED', createUserAccount: true })
const salary = ref<SalaryLine[]>([{ componentCode: 'BASIC', amount: null }, { componentCode: 'HRA', amount: null }])
const steps = ref<{ value: string; label: string; fields: FieldDef[] }[]>([
  { value: '1', label: 'employees.stepPerson', fields: [
    { key: 'firstName', required: true }, { key: 'middleName' }, { key: 'lastName', required: true }, { key: 'nativeFullName', hint: 'hints.nativeName' },
    { key: 'workEmail', type: 'email', required: true }, { key: 'mobilePhone' }, { key: 'dateOfBirth', type: 'date' }, { key: 'gender', type: 'select', options: 'enum:Gender' },
    { key: 'nationality', type: 'select', options: 'countries' }, { key: 'employeeNumber', hint: 'hints.autoNumber' }
  ] },
  { value: '2', label: 'employees.stepJob', fields: [
    { key: 'hireDate', type: 'date', required: true }, { key: 'employmentType', type: 'select', options: 'enum:EmploymentType', required: true },
    { key: 'legalEntityId', type: 'select', options: 'legalEntities', required: true }, { key: 'branchId', type: 'select', options: 'branches' },
    { key: 'departmentId', type: 'select', options: 'departments', required: true }, { key: 'teamId', type: 'select', options: 'teams' },
    { key: 'positionId', type: 'select', options: 'positions' }, { key: 'gradeId', type: 'select', options: 'grades' },
    { key: 'managerId', type: 'employee' }, { key: 'functionalManagerId', type: 'employee', hint: 'hints.functionalManager' }, { key: 'costCenterId', type: 'select', options: 'costCenters' },
    { key: 'jobTitle', required: true, span: 2 }
  ] },
  { value: '3', label: 'employees.stepContract', fields: [
    { key: 'contractType', type: 'select', options: 'enum:ContractType', required: true }, { key: 'contractEndDate', type: 'date', showWhen: x => x.contractType !== 'Unlimited' },
    { key: 'probationMonths', type: 'number', min: 0, max: 12 }, { key: 'noticePeriodDays', type: 'number', min: 0 }, { key: 'weeklyHours', type: 'decimal', min: 1, max: 80 },
    { key: 'createUserAccount', type: 'bool', hint: 'hints.createUserAccount' }
  ] },
  { value: '4', label: 'employees.stepSalary', fields: [{ key: 'currency', type: 'select', options: 'currencies', required: true }] }
])
/** The dimension fields follow the chosen company: only dimensions that apply to it are shown. */
async function loadDimensions() {
  const fields = steps.value[1].fields.filter(f => !f.key.startsWith('dim:'))
  const dims = await dimensionFieldDefs(m.value.legalEntityId)
  fields.splice(fields.length - 1, 0, ...dims)
  steps.value[1].fields = fields
  const keys = new Set(dims.map(d => d.key))
  for (const k of Object.keys(m.value)) if (k.startsWith('dim:') && !keys.has(k)) delete m.value[k]
}
onMounted(loadDimensions)
watch(() => m.value.legalEntityId, loadDimensions)
const current = computed(() => steps.value.find(s => s.value === step.value)!)
function valid(s: (typeof steps.value)[number]) {
  return s.fields.every(f => !f.required || (f.showWhen && !f.showWhen(m.value)) || (m.value[f.key] !== null && m.value[f.key] !== undefined && m.value[f.key] !== ''))
}
const result = ref<{ employeeId: string; employeeNumber: string; temporaryPassword: string | null } | null>(null)
const saving = ref(false)
async function submit() {
  saving.value = true; errors.value = {}
  try {
    result.value = await http.post('/employees', {
      ...withDimensions(m.value), employeeNumber: m.value.employeeNumber || null, customFieldsJson: null,
      salary: salary.value.filter(l => l.componentCode && l.amount).map(l => ({ componentCode: l.componentCode, amount: l.amount }))
    })
  } catch (e) {
    if (e instanceof ApiError && e.fieldErrors) {
      errors.value = e.fieldErrors
      const first = steps.value.find(s => s.fields.some(f => errors.value[f.key]))
      if (first) step.value = first.value
    }
    notify.error(e)
  } finally { saving.value = false }
}
const copy = (s: string) => navigator.clipboard.writeText(s).then(() => notify.success('common.copied'))
</script>

<template>
  <div class="mx-auto max-w-4xl">
    <PageHeader :title="$t('employees.hire')" back="/employees" />
    <Stepper v-model:value="step" class="mb-4">
      <StepList><Step v-for="s in steps" :key="s.value" :value="s.value">{{ $t(s.label) }}</Step></StepList>
    </Stepper>
    <div class="hcm-card">
      <DynamicForm :fields="current.fields" :model="m" :errors="errors" />
      <div v-if="step === '4'" class="mt-4"><SalaryLines v-model="salary" :currency="m.currency" /></div>
      <div class="mt-6 flex justify-between">
        <Button v-if="step !== '1'" :label="$t('common.back')" icon="pi pi-arrow-left" text class="rtl:[&_.pi]:rotate-180" @click="step = String(Number(step) - 1)" />
        <span v-else />
        <Button v-if="step !== '4'" :label="$t('common.next')" icon="pi pi-arrow-right" icon-pos="right" :disabled="!valid(current)" @click="step = String(Number(step) + 1)" />
        <Button v-else :label="$t('employees.completeHire')" icon="pi pi-check" :loading="saving" :disabled="!steps.every(valid)" @click="submit" />
      </div>
    </div>
    <Dialog :visible="!!result" modal :closable="false" :header="$t('employees.hired')" :style="{ width: '28rem' }">
      <p>{{ $t('employees.hiredMessage', { number: result?.employeeNumber }) }}</p>
      <Message v-if="result?.temporaryPassword" severity="info" :closable="false" class="mt-3">
        {{ $t('employees.tempPassword') }}
        <span class="mt-1 flex items-center gap-2 font-mono text-base" dir="ltr">{{ result.temporaryPassword }}<Button icon="pi pi-copy" text rounded size="small" :aria-label="$t('common.copy')" @click="copy(result.temporaryPassword!)" /></span>
        <span class="mt-1 block text-xs">{{ $t('employees.tempPasswordHint') }}</span>
      </Message>
      <template #footer>
        <Button :label="$t('employees.hireAnother')" text @click="router.go(0)" />
        <Button :label="$t('employees.openRecord')" @click="router.replace(`/employees/${result!.employeeId}`)" />
      </template>
    </Dialog>
  </div>
</template>
