<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import EmployeePicker from '@/components/EmployeePicker.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { useNotify } from '@/composables/useNotify'
import { useI18n } from 'vue-i18n'

interface Step { id: string | null; sequence: number; name: string; approverType: string; approverValue: string | null; mode: string; condition: string | null; slaHours: number | null; slaAction: string; escalateToType: string | null; escalateToValue: string | null; allowDelegation: boolean; skipIfApproverIsInitiator: boolean; requireComment: boolean; nodeId: string | null }
const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const notify = useNotify()
const isNew = route.params.id === 'new'
const id = ref<string | null>(isNew ? null : String(route.params.id))
const def = ref<Model>({ code: '', name: '', subjectType: 'LeaveRequest', priority: 0, triggerCondition: '', autoApproveWhenNoApprover: false, allowCancelByInitiator: true, isActive: true, designerJson: '{}' })
const steps = ref<Step[]>([])
const version = ref(1)
const headerFields: FieldDef[] = [
  { key: 'code', required: true }, { key: 'name', required: true }, { key: 'subjectType', type: 'select', options: 'enum:WorkflowSubjectType', required: true },
  { key: 'priority', type: 'number', hint: 'admin.priorityHint' }, { key: 'triggerCondition', type: 'code', rows: 2, span: 2, hint: 'admin.triggerHint' },
  { key: 'autoApproveWhenNoApprover', type: 'bool' }, { key: 'allowCancelByInitiator', type: 'bool' }, { key: 'isActive', type: 'bool' }
]
onMounted(async () => {
  if (!id.value) { steps.value = [newStep(1, 'LineManager', t('admin.stepManager'))]; return }
  const d = await notify.attempt(() => http.get<Model>(`/workflow/definitions/${id.value}`))
  if (d) { def.value = { ...d, triggerCondition: d.triggerCondition ?? '' }; steps.value = d.steps; version.value = d.version }
})
function newStep(sequence: number, approverType = 'Role', name = ''): Step {
  return { id: null, sequence, name, approverType, approverValue: null, mode: 'AnyOne', condition: null, slaHours: 48, slaAction: 'Notify', escalateToType: null, escalateToValue: null, allowDelegation: true, skipIfApproverIsInitiator: true, requireComment: false, nodeId: crypto.randomUUID() }
}
const levels = computed(() => {
  const m = new Map<number, Step[]>()
  for (const s of steps.value) m.set(s.sequence, [...(m.get(s.sequence) ?? []), s])
  return [...m.entries()].sort(([a], [b]) => a - b)
})
function renumber() {
  const order = [...new Set(steps.value.map(s => s.sequence))].sort((a, b) => a - b)
  steps.value.forEach(s => (s.sequence = order.indexOf(s.sequence) + 1))
}
const addLevel = () => { const s = newStep((levels.value.at(-1)?.[0] ?? 0) + 1); steps.value.push(s); edit(s) }
const addParallel = (seq: number) => { const s = newStep(seq); steps.value.push(s); edit(s) }
function moveLevel(seq: number, dir: number) {
  const target = seq + dir
  if (target < 1 || target > levels.value.length) return
  steps.value.forEach(s => (s.sequence = s.sequence === seq ? target : s.sequence === target ? seq : s.sequence))
}
function removeStep(s: Step) { steps.value = steps.value.filter(x => x !== s); renumber() }

const editing = ref<{ step: Step; model: Model } | null>(null)
const valueHint: Record<string, string> = { NthLevelManager: 'admin.approverNth', Role: 'admin.approverRole', UserGroup: 'admin.approverGroup', SpecificUser: 'admin.approverUser', DepartmentHead: 'admin.approverDept' }
const stepFields: FieldDef[] = [
  { key: 'name', required: true, span: 2 }, { key: 'approverType', type: 'select', options: 'enum:ApproverType', required: true },
  { key: 'approverValue', type: 'select', options: 'userGroupCodes', showWhen: m => m.approverType === 'UserGroup' || m.approverType === 'Role' },
  { key: 'approverValue', type: 'user', showWhen: m => m.approverType === 'SpecificUser' },
  { key: 'approverValue', type: 'number', showWhen: m => m.approverType === 'NthLevelManager', hint: 'admin.approverNth' },
  { key: 'mode', type: 'select', options: 'enum:ApprovalMode', hint: 'admin.modeHint' }, { key: 'condition', type: 'code', rows: 2, span: 2, hint: 'admin.conditionHint' },
  { key: 'slaHours', type: 'number' }, { key: 'slaAction', type: 'select', options: 'enum:SlaBreachAction' },
  { key: 'escalateToType', type: 'select', options: 'enum:ApproverType', showWhen: m => m.slaAction === 'Escalate' }, { key: 'escalateToValue', showWhen: m => m.slaAction === 'Escalate' },
  { key: 'allowDelegation', type: 'bool' }, { key: 'skipIfApproverIsInitiator', type: 'bool' }, { key: 'requireComment', type: 'bool' }
]
function edit(s: Step) { editing.value = { step: s, model: { ...s, approverValue: s.approverType === 'NthLevelManager' && s.approverValue ? Number(s.approverValue) : s.approverValue } } }
function commit() {
  const m = editing.value!.model
  Object.assign(editing.value!.step, { ...m, approverValue: m.approverValue === null || m.approverValue === undefined || m.approverValue === '' ? null : String(m.approverValue) })
  editing.value = null
}
const valid = computed(() => !!def.value.code && !!def.value.name && steps.value.length > 0 && steps.value.every(s => s.name && (['LineManager', 'Initiator', 'DepartmentHead'].includes(s.approverType) || s.approverValue)))
async function save() {
  const body = { ...def.value, id: id.value, triggerCondition: def.value.triggerCondition || null, designerJson: JSON.stringify({ layout: 'levels' }), steps: steps.value.map(s => ({ ...s, condition: s.condition || null })) }
  const newId = await notify.attempt(() => http.post<string>('/workflow/definitions', body), 'admin.workflowSaved')
  if (newId && newId !== id.value) { id.value = newId; router.replace(`/admin/workflows/${newId}`) }
}
// Preview who would approve
const previewEmp = ref<string | null>(null)
const preview = ref<{ sequence: number; name: string; skipped: boolean; approvers: { userId: string; displayName: string | null }[] }[] | null>(null)
async function runPreview() {
  preview.value = (await notify.attempt(() => http.post<NonNullable<typeof preview.value>>(`/workflow/definitions/${id.value}/preview`, { employeeId: previewEmp.value, context: {} }))) ?? null
}
const approverText = (s: Step) => `${t(`enums.ApproverType.${s.approverType}`)}${s.approverValue ? `: ${s.approverValue}` : ''}`
void valueHint
</script>

<template>
  <div>
    <PageHeader :title="isNew ? $t('admin.newWorkflow') : def.name" :subtitle="isNew ? undefined : `${def.code} · v${version}`" back="/admin/workflows">
      <Button :label="$t('common.save')" icon="pi pi-check" :disabled="!valid" @click="save" />
    </PageHeader>
    <Message v-if="!isNew" severity="info" :closable="false" class="mb-4">{{ $t('admin.versionHint') }}</Message>
    <div class="grid gap-4 xl:grid-cols-3">
      <div class="hcm-card xl:col-span-1"><DynamicForm :fields="headerFields" :model="def" /></div>
      <div class="hcm-card xl:col-span-2">
        <h3 class="mb-4 font-semibold">{{ $t('admin.approvalFlow') }}</h3>
        <div class="flex flex-col items-center">
          <div class="rounded-full bg-surface-100 px-4 py-1.5 text-sm dark:bg-surface-800"><i class="pi pi-send me-1" />{{ $t('admin.submitted') }}</div>
          <template v-for="[seq, list] in levels" :key="seq">
            <div class="h-6 w-px bg-surface-300 dark:bg-surface-600" />
            <div class="w-full rounded-xl border border-dashed border-surface-300 p-3 dark:border-surface-600">
              <div class="mb-2 flex items-center justify-between text-xs text-surface-500">
                <span>{{ $t('admin.level', { n: seq }) }}<template v-if="list.length > 1"> · {{ $t('admin.parallel') }}</template></span>
                <span><Button icon="pi pi-arrow-up" text rounded size="small" :aria-label="$t('common.previous')" @click="moveLevel(seq, -1)" /><Button icon="pi pi-arrow-down" text rounded size="small" :aria-label="$t('common.next')" @click="moveLevel(seq, 1)" /><Button icon="pi pi-plus" :label="$t('admin.parallelStep')" text size="small" @click="addParallel(seq)" /></span>
              </div>
              <div class="flex flex-wrap justify-center gap-3">
                <button v-for="s in list" :key="s.nodeId ?? s.id ?? s.name" type="button" class="group relative w-60 rounded-lg border border-surface-200 bg-surface-0 p-3 text-start shadow-sm hover:border-primary-400 dark:border-surface-700 dark:bg-surface-900" @click="edit(s)">
                  <p class="font-medium">{{ s.name || $t('admin.untitledStep') }}</p>
                  <p class="text-xs text-surface-500">{{ approverText(s) }}</p>
                  <div class="mt-1 flex flex-wrap gap-1">
                    <Tag v-if="s.condition" :value="$t('admin.conditional')" severity="info" class="!text-[10px]" />
                    <Tag v-if="s.slaHours" :value="`SLA ${s.slaHours}h · ${$t(`enums.SlaBreachAction.${s.slaAction}`)}`" severity="secondary" class="!text-[10px]" />
                    <Tag v-if="s.mode === 'All'" :value="$t('enums.ApprovalMode.All')" severity="warn" class="!text-[10px]" />
                  </div>
                  <span class="absolute end-1 top-1 hidden group-hover:block"><Button icon="pi pi-times" text rounded size="small" severity="danger" :aria-label="$t('common.delete')" @click.stop="removeStep(s)" /></span>
                </button>
              </div>
            </div>
          </template>
          <div class="h-6 w-px bg-surface-300 dark:bg-surface-600" />
          <Button :label="$t('admin.addLevel')" icon="pi pi-plus" outlined size="small" @click="addLevel" />
          <div class="h-6 w-px bg-surface-300 dark:bg-surface-600" />
          <div class="rounded-full bg-green-100 px-4 py-1.5 text-sm text-green-800 dark:bg-green-900/30 dark:text-green-200"><i class="pi pi-check me-1" />{{ $t('enums.WorkflowStatus.Approved') }}</div>
        </div>
        <div v-if="id" class="mt-6 border-t border-surface-200 pt-4 dark:border-surface-700">
          <h4 class="mb-2 text-sm font-semibold">{{ $t('admin.simulate') }}</h4>
          <div class="flex flex-wrap gap-2"><EmployeePicker v-model="previewEmp" class="w-72" /><Button :label="$t('admin.simulate')" icon="pi pi-play" outlined :disabled="!previewEmp" @click="runPreview" /></div>
          <ol v-if="preview" class="mt-3 space-y-1 text-sm">
            <li v-for="p in preview" :key="`${p.sequence}-${p.name}`" :class="p.skipped ? 'text-surface-400 line-through' : ''">{{ p.sequence }}. {{ p.name }} → {{ p.approvers.map(a => a.displayName).join(', ') || $t('admin.noApprover') }}</li>
          </ol>
        </div>
      </div>
    </div>
    <Dialog :visible="!!editing" modal :header="$t('admin.step')" :style="{ width: '40rem' }" :breakpoints="{ '768px': '96vw' }" @update:visible="v => !v && (editing = null)">
      <DynamicForm v-if="editing" :fields="stepFields" :model="editing.model" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="editing = null" /><Button :label="$t('common.ok')" :disabled="!editing?.model.name" @click="commit" /></template>
    </Dialog>
  </div>
</template>
