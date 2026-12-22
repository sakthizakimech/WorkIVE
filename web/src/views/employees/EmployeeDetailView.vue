<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Avatar from 'primevue/avatar'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Menu from 'primevue/menu'
import Message from 'primevue/message'
import Skeleton from 'primevue/skeleton'
import Tag from 'primevue/tag'
import Checkbox from 'primevue/checkbox'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Timeline from 'primevue/timeline'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import SalaryLines, { type SalaryLine } from '@/components/SalaryLines.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { customFieldDefs, customFieldJson, customFieldValues, dimensionFieldDefs, dimensionModel, jobFields, withDimensions, personalBody, personalFields, personalModel, type CustomFieldDef } from '@/resources/employeeForms'
import { fmtDate, fmtMoney, fmtNumber, initials, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'
import { useI18n } from 'vue-i18n'
import CostAllocationCard from '@/components/CostAllocationCard.vue'

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const notify = useNotify()
const session = useSession()
const id = computed(() => String(route.params.id))
const e = ref<Model | null>(null)
const tab = ref(String(route.query.tab ?? 'personal'))
const cfDefs = ref<CustomFieldDef[]>([])
async function load() {
  e.value = (await notify.attempt(() => http.get<Model>(`/employees/${id.value}`))) ?? null
}
const dimDefs = ref<FieldDef[]>([])
onMounted(async () => {
  await load()
  await loadDefs()
})
/** Custom fields and dimensions that apply to the employee's company. */
async function loadDefs() {
  const le = e.value?.legalEntityId as string | undefined
  ;[cfDefs.value, dimDefs.value] = await Promise.all([
    http.get<CustomFieldDef[]>('/organization/custom-fields/Employee', le ? { legalEntityId: le } : undefined).catch(() => []), dimensionFieldDefs(le)])
}
watch(id, async () => { await load(); await loadDefs() })
const cfFields = computed(() => customFieldDefs(cfDefs.value, e.value?.countryCode))
const cfValues = computed(() => customFieldValues(e.value?.customFieldsJson))
const can = (...p: string[]) => session.can(...p)

/** Handles an UpdateResult: applied immediately, or routed for approval. */
function applied(r: { applied: boolean; changeRequestId: string | null } | undefined) {
  if (!r) return false
  if (r.applied) notify.success('common.saved'); else notify.info('employees.sentForApproval')
  load(); return true
}

// ---- Generic dialog ----
interface Editor { title: string; fields: FieldDef[]; model: Model; save: (m: Model) => Promise<boolean>; extra?: 'salary'; width?: string }
const editor = ref<Editor | null>(null)
const salaryLines = ref<SalaryLine[]>([])
const saving = ref(false)
async function runEditor() {
  saving.value = true
  try { if (await editor.value!.save(editor.value!.model)) editor.value = null } finally { saving.value = false }
}
const editorValid = computed(() => !!editor.value && editor.value.fields.every(f => !f.required || (f.showWhen && !f.showWhen(editor.value!.model)) || (editor.value!.model[f.key] ?? '') !== ''))

function editPersonal() {
  editor.value = {
    title: t('employees.editPersonal'), width: '48rem', fields: [...personalFields, ...cfFields.value], model: { ...personalModel(e.value!), ...cfValues.value },
    save: async m => applied(await notify.attempt(() => http.put<{ applied: boolean; changeRequestId: string | null }>(`/employees/${id.value}/personal`, personalBody(id.value, m, cfFields.value.length ? customFieldJson(m) : e.value!.customFieldsJson))))
  }
}
async function changeJob() {
  const x = e.value!
  salaryLines.value = []
  const dimFields = await dimensionFieldDefs(x.legalEntityId)
  editor.value = {
    title: t('employees.changeJob'), width: '48rem', fields: [...jobFields, ...dimFields], extra: 'salary',
    model: { kind: 'Transfer', effectiveFrom: isoDate(new Date()), legalEntityId: x.legalEntityId, branchId: x.branchId, departmentId: x.departmentId, teamId: x.teamId, positionId: x.positionId, gradeId: x.gradeId, managerId: x.managerId, functionalManagerId: x.functionalManagerId, costCenterId: x.costCenterId, jobTitle: x.jobTitle, requireApproval: false, currency: x.salaryHistory?.[0]?.currency ?? 'AED', ...dimensionModel(x.dimensions) },
    save: async m => applied(await notify.attempt(() => http.post<{ applied: boolean; changeRequestId: string | null }>(`/employees/${id.value}/job`, {
      ...withDimensions(m), employeeId: id.value, newSalary: salaryLines.value.some(l => l.componentCode && l.amount) ? salaryLines.value.filter(l => l.componentCode && l.amount) : null
    })))
  }
}
function editDimensions() {
  editor.value = {
    title: t('employees.editDimensions'), fields: dimDefs.value, model: dimensionModel(e.value!.dimensions),
    save: async m => (await notify.attempt(() => http.put(`/employees/${id.value}/dimensions`, { ...withDimensions(m), employeeId: id.value }), 'common.saved')) !== undefined && (load(), true)
  }
}
function changeSalary() {
  const cur = e.value!.salaryHistory?.[0]
  salaryLines.value = cur ? cur.components.map((c: Model) => ({ componentCode: c.code, amount: c.amount })) : [{ componentCode: 'BASIC', amount: null }]
  editor.value = {
    title: t('employees.changeSalary'), extra: 'salary', width: '44rem',
    fields: [{ key: 'effectiveFrom', type: 'date', required: true }, { key: 'reason', type: 'select', options: 'enum:SalaryChangeReason', required: true }, { key: 'currency', type: 'select', options: 'currencies', required: true }, { key: 'notes', type: 'text' }],
    model: { effectiveFrom: isoDate(new Date()), reason: 'Increment', currency: cur?.currency ?? 'AED' },
    save: async m => (await notify.attempt(() => http.post(`/employees/${id.value}/salary`, { ...m, employeeId: id.value, components: salaryLines.value.filter(l => l.componentCode && l.amount) }), 'common.saved')) !== undefined && (load(), true)
  }
}
const simple = (title: string, path: string, fields: FieldDef[], model: Model = {}, method: 'post' | 'put' = 'post') => {
  editor.value = { title, fields, model, save: async m => (await notify.attempt(() => http[method](`/employees/${id.value}${path}`, { ...m, employeeId: id.value }), 'common.saved')) !== undefined && (load(), true) }
}
const addDocument = (doc?: Model) => simple(t('employees.document'), '/documents', [
  { key: 'documentType', type: 'select', options: 'lookup:DOCUMENT_TYPE', required: true }, { key: 'number', required: true }, { key: 'issuingCountry', type: 'select', options: 'countries' },
  { key: 'issueDate', type: 'date' }, { key: 'expiryDate', type: 'date' }, { key: 'fileId', type: 'file' }
], doc ? { documentId: doc.id, ...doc } : {})
const addDependent = () => simple(t('employees.dependent'), '/dependents', [
  { key: 'name', required: true }, { key: 'relation', type: 'select', options: 'enum:DependentRelation', required: true }, { key: 'dateOfBirth', type: 'date' },
  { key: 'gender', type: 'select', options: 'enum:Gender' }, { key: 'nationality', type: 'select', options: 'countries' }, { key: 'isInsured', type: 'bool' }
], { gender: 'Unspecified', isInsured: false })
const addContract = () => simple(t('employees.contract'), '/contracts', [
  { key: 'contractType', type: 'select', options: 'enum:ContractType', required: true }, { key: 'employmentType', type: 'select', options: 'enum:EmploymentType', required: true },
  { key: 'from', type: 'date', required: true }, { key: 'to', type: 'date' }, { key: 'noticePeriodDays', type: 'number' }, { key: 'probationMonths', type: 'number' },
  { key: 'weeklyHours', type: 'decimal' }, { key: 'fileId', type: 'file' }
], { contractType: 'Unlimited', employmentType: e.value?.employmentType, from: isoDate(new Date()), noticePeriodDays: 30, probationMonths: 0, weeklyHours: 40 })
function addBank() {
  editor.value = {
    title: t('employees.bankAccount'), fields: [{ key: 'bankName', required: true }, { key: 'accountName', required: true }, { key: 'accountNumber', required: true }, { key: 'iban' }, { key: 'routingCode', hint: 'hints.routingCode' }, { key: 'swiftCode' }, { key: 'currency', type: 'select', options: 'currencies', required: true }, { key: 'makePrimary', type: 'bool' }],
    model: { currency: 'AED', makePrimary: true, accountName: e.value?.displayName },
    save: async m => applied(await notify.attempt(() => http.post<{ applied: boolean; changeRequestId: string | null }>(`/employees/${id.value}/bank-accounts`, { ...m, employeeId: id.value })))
  }
}
const addChecklist = () => simple(t('employees.checklistItem'), '/checklist', [
  { key: 'kind', type: 'select', options: 'enum:ChecklistKind', required: true }, { key: 'title', required: true }, { key: 'ownerRole' }, { key: 'dueDate', type: 'date' }, { key: 'isBlocking', type: 'bool' }
], { kind: e.value?.status === 'OnNotice' ? 'Offboarding' : 'Onboarding', isBlocking: false })
const probation = (action: 'Confirm' | 'Extend') => simple(action === 'Confirm' ? t('employees.confirmProbation') : t('employees.extendProbation'), '/probation', [{ key: 'date', type: 'date', required: true, label: action === 'Confirm' ? 'fields.confirmationDate' : 'fields.probationEndDate' }], { action, date: isoDate(new Date()) })
// Move to another company of the group: settlement or continuous service, leave handling, new number, contract and salary.
function companyTransfer() {
  const x = e.value!
  salaryLines.value = []
  editor.value = {
    title: t('employees.companyTransfer'), width: '50rem', extra: 'salary',
    fields: [
      { key: 'legalEntityId', label: 'fields.newLegalEntityId', type: 'select', options: 'legalEntities', required: true }, { key: 'effectiveDate', type: 'date', required: true, hint: 'hints.transferDate' },
      { key: 'mode', label: 'fields.transferMode', type: 'select', options: 'enum:TransferServiceMode', required: true, hint: 'hints.transferMode' },
      { key: 'leaveHandling', type: 'select', options: 'enum:TransferLeaveHandling', required: true },
      { key: 'departmentId', type: 'select', options: 'departments', required: true }, { key: 'branchId', type: 'select', options: 'branches' },
      { key: 'positionId', type: 'select', options: 'positions' }, { key: 'gradeId', type: 'select', options: 'grades' },
      { key: 'managerId', type: 'employee' }, { key: 'costCenterId', type: 'select', options: 'costCenters' },
      { key: 'jobTitle', required: true }, { key: 'newEmployeeNumber', hint: 'hints.keepNumber' },
      { key: 'contractType', type: 'select', options: 'enum:ContractType', hint: 'hints.newContract' }, { key: 'contractEndDate', type: 'date', showWhen: m => !!m.contractType && m.contractType !== 'Unlimited' },
      { key: 'currency', type: 'select', options: 'currencies' }, { key: 'notes', type: 'textarea' }
    ],
    model: { mode: 'ContinuousService', leaveHandling: 'Carry', jobTitle: x.jobTitle, currency: x.salaryHistory?.[0]?.currency },
    save: async m => (await notify.attempt(() => http.post(`/employees/${id.value}/company-transfer`, {
      ...m, employeeId: id.value, salary: salaryLines.value.some(l => l.componentCode && l.amount) ? salaryLines.value.filter(l => l.componentCode && l.amount) : null
    }), 'employees.companyTransferDone')) !== undefined && (load(), true)
  }
}
function rehire() {
  const x = e.value!
  salaryLines.value = x.salaryHistory?.[0]?.components?.map((c: Model) => ({ componentCode: c.code, amount: c.amount })) ?? [{ componentCode: 'BASIC', amount: null }]
  editor.value = {
    title: t('employees.rehire'), width: '50rem', extra: 'salary',
    fields: [
      { key: 'hireDate', type: 'date', required: true }, { key: 'employmentType', type: 'select', options: 'enum:EmploymentType', required: true },
      { key: 'legalEntityId', type: 'select', options: 'legalEntities', required: true }, { key: 'departmentId', type: 'select', options: 'departments', required: true },
      { key: 'branchId', type: 'select', options: 'branches' }, { key: 'positionId', type: 'select', options: 'positions' }, { key: 'gradeId', type: 'select', options: 'grades' },
      { key: 'managerId', type: 'employee' }, { key: 'costCenterId', type: 'select', options: 'costCenters' }, { key: 'jobTitle', required: true },
      { key: 'contractType', type: 'select', options: 'enum:ContractType', required: true }, { key: 'contractEndDate', type: 'date', showWhen: m => m.contractType !== 'Unlimited' },
      { key: 'probationMonths', type: 'number', min: 0, max: 12 }, { key: 'noticePeriodDays', type: 'number', min: 0 }, { key: 'weeklyHours', type: 'decimal', min: 1, max: 80 },
      { key: 'currency', type: 'select', options: 'currencies', required: true }, { key: 'newEmployeeNumber', hint: 'hints.keepNumber' },
      { key: 'continuousService', type: 'bool', hint: 'hints.continuousService' }
    ],
    model: { hireDate: isoDate(new Date()), employmentType: 'FullTime', legalEntityId: x.legalEntityId, departmentId: x.departmentId, jobTitle: x.jobTitle, contractType: 'Unlimited',
      probationMonths: 3, noticePeriodDays: 30, weeklyHours: 40, currency: x.salaryHistory?.[0]?.currency ?? 'AED', continuousService: false },
    save: async m => (await notify.attempt(() => http.post(`/employees/${id.value}/rehire`, {
      ...m, employeeId: id.value, salary: salaryLines.value.filter(l => l.componentCode && l.amount)
    }), 'employees.rehired')) !== undefined && (load(), true)
  }
}
// ---- Roles in a second company of the group ----
const assignments = ref<Model[]>([])
async function loadAssignments() {
  assignments.value = await http.get<Model[]>('/employees/secondary-assignments', { employeeId: id.value }).catch(() => [])
}
onMounted(loadAssignments)
watch(id, loadAssignments)
const assignmentFields = (isNew: boolean): FieldDef[] => [
  ...(isNew ? [{ key: 'legalEntityId', label: 'fields.hostLegalEntityId', type: 'select', options: 'legalEntities', required: true } as FieldDef,
    { key: 'kind', type: 'select', options: 'enum:AssignmentKind', required: true, hint: 'hints.assignmentKind' } as FieldDef] : []),
  { key: 'departmentId', type: 'select', options: 'departments' }, { key: 'positionId', type: 'select', options: 'positions' },
  { key: 'managerId', label: 'fields.hostManagerId', type: 'employee' }, { key: 'jobTitle', required: true },
  { key: 'startDate', type: 'date', required: true }, { key: 'endDate', type: 'date' },
  { key: 'fte', type: 'decimal', min: 0.01, max: 1, required: true, hint: 'hints.assignmentFte' },
  { key: 'paidByHost', type: 'bool', hint: 'hints.paidByHost' },
  { key: 'rechargePercent', type: 'decimal', min: 0, max: 100, showWhen: m => !m.paidByHost, hint: 'hints.rechargePercent' },
  { key: 'notes', type: 'textarea', span: 2 }
]
function editAssignment(a?: Model) {
  editor.value = {
    title: t('employees.secondaryAssignment'), width: '48rem', fields: assignmentFields(!a),
    model: a ? { ...a } : { kind: 'Concurrent', startDate: isoDate(new Date()), fte: 0.5, paidByHost: false, rechargePercent: 0, jobTitle: e.value?.jobTitle },
    save: async m => {
      const body = { ...m, employeeId: id.value, assignmentId: a?.id, rechargePercent: m.paidByHost ? 0 : (m.rechargePercent ?? 0) }
      const ok = (await notify.attempt(() => a
        ? http.put(`/employees/${id.value}/secondary-assignments/${a.id}`, body)
        : http.post(`/employees/${id.value}/secondary-assignments`, body), 'common.saved')) !== undefined
      if (ok) loadAssignments()
      return ok
    }
  }
}
function endAssignment(a: Model) {
  editor.value = {
    title: t('employees.endAssignment'), fields: [{ key: 'endDate', type: 'date', required: true }], model: { endDate: isoDate(new Date()) },
    save: async m => {
      const ok = (await notify.attempt(() => http.post(`/employees/${id.value}/secondary-assignments/${a.id}/end`, { employeeId: id.value, assignmentId: a.id, endDate: m.endDate }), 'common.saved')) !== undefined
      if (ok) loadAssignments()
      return ok
    }
  }
}
async function deleteAssignment(a: Model) {
  if (!(await notify.ask('common.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/employees/${id.value}/secondary-assignments/${a.id}`), 'common.deleted')) !== undefined) loadAssignments()
}
// Scheme registration date (GOSI / GPSSA rates by law), Singapore Self-Help Group fund and work pass.
async function statutoryDetails() {
  const cur = await notify.attempt(() => http.get<Model>(`/payroll/statutory-details/${id.value}`))
  if (!cur) return
  editor.value = {
    title: t('employees.statutoryDetails'), width: '40rem',
    fields: [
      { key: 'pensionRegistrationDate', type: 'date', hint: 'hints.pensionRegistrationDate' },
      { key: 'sgShgFund', type: 'select', options: 'enum:SgShgFund', required: true, showWhen: () => e.value?.countryCode === 'SG', hint: 'hints.sgShgFund' },
      { key: 'sgPassType', type: 'select', options: 'enum:SgPassType', required: true, showWhen: () => e.value?.countryCode === 'SG' }
    ],
    model: { ...cur },
    save: async m => (await notify.attempt(() => http.put(`/payroll/statutory-details/${id.value}`, { ...m, employeeId: id.value }), 'common.saved')) !== undefined
  }
}
const separate = () => simple(t('employees.initiateSeparation'), '/separation', [
  { key: 'type', type: 'select', options: 'enum:TerminationType', required: true }, { key: 'noticeDate', type: 'date', required: true }, { key: 'lastWorkingDate', type: 'date', required: true }, { key: 'reason', type: 'textarea', required: true, span: 2 }
], { type: 'Resignation', noticeDate: isoDate(new Date()) })

async function remove(path: string, confirmKey = 'common.confirmDelete') {
  if (!(await notify.ask(confirmKey, { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/employees/${id.value}${path}`), 'common.deleted')) !== undefined) load()
}
async function post(path: string, body: Model = {}, confirmKey?: string) {
  if (confirmKey && !(await notify.ask(confirmKey, { danger: true }))) return
  if ((await notify.attempt(() => http.post(`/employees/${id.value}${path}`, { employeeId: id.value, ...body }), 'common.saved')) !== undefined) load()
}
async function toggleChecklist(item: Model) {
  await notify.attempt(() => http.put(`/employees/${id.value}/checklist/${item.id}`, { completed: !item.isCompleted }))
  load()
}
async function deleteEmployee() {
  if (!(await notify.ask('employees.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/employees/${id.value}`), 'common.deleted')) !== undefined) router.replace('/employees')
}
async function uploadPhoto(ev: Event) {
  const file = (ev.target as HTMLInputElement).files?.[0]
  ;(ev.target as HTMLInputElement).value = ''
  if (!file) return
  const f = await notify.attempt(() => http.upload<{ id: string }>('/files', file, { category: 'photo', isPublic: 'true', ownerType: 'Employee', ownerId: id.value }))
  if (f && (await notify.attempt(() => http.put(`/employees/${id.value}/photo`, { photoUrl: `/api/v1/public/files/${f.id}` }), 'common.saved')) !== undefined) load()
}
const download = (fileId: string) => notify.attempt(() => http.download(`/files/${fileId}`))

// ---- End of service ----
const eos = ref<Model | null>(null)
const eosInput = ref<Model>({ asOf: isoDate(new Date()), terminationType: 'Resignation' })
async function estimate() {
  eos.value = (await notify.attempt(() => http.get<Model>(`/employees/${id.value}/end-of-service`, eosInput.value))) ?? null
}

const actions = computed(() => {
  const x = e.value
  if (!x) return []
  return [
    { label: t('employees.changeJob'), icon: 'pi pi-briefcase', visible: can(P.Employees.Transfer, P.Employees.Promote), command: changeJob },
    { label: t('employees.changeSalary'), icon: 'pi pi-money-bill', visible: can(P.Employees.SalaryEdit), command: changeSalary },
    { label: t('employees.confirmProbation'), icon: 'pi pi-check-circle', visible: x.status === 'Probation' && can(P.Employees.ConfirmProbation), command: () => probation('Confirm') },
    { label: t('employees.extendProbation'), icon: 'pi pi-calendar-plus', visible: x.status === 'Probation' && can(P.Employees.ConfirmProbation), command: () => probation('Extend') },
    { label: t('employees.statutoryDetails'), icon: 'pi pi-id-card', visible: can(P.Payroll.TaxProfileManage), command: statutoryDetails },
    { label: t('employees.companyTransfer'), icon: 'pi pi-arrow-right-arrow-left', visible: !['OnNotice', 'Terminated'].includes(x.status) && can(P.Employees.Transfer), command: companyTransfer },
    { label: t('employees.rehire'), icon: 'pi pi-replay', visible: x.status === 'Terminated' && can(P.Employees.Create), command: rehire },
    { label: t('employees.initiateSeparation'), icon: 'pi pi-sign-out', visible: !['OnNotice', 'Terminated'].includes(x.status) && can(P.Employees.Terminate), command: separate },
    { label: t('employees.withdrawSeparation'), icon: 'pi pi-undo', visible: x.status === 'OnNotice' && can(P.Employees.Terminate), command: () => remove('/separation', 'employees.confirmWithdrawSeparation') },
    { label: t('employees.completeSeparation'), icon: 'pi pi-flag', visible: x.status === 'OnNotice' && can(P.Employees.Terminate), command: () => post('/separation/complete', {}, 'employees.confirmCompleteSeparation') },
    { separator: true, visible: can(P.Employees.Delete) },
    { label: t('common.delete'), icon: 'pi pi-trash', class: 'text-red-600', visible: can(P.Employees.Delete), command: deleteEmployee }
  ]
})
const menu = ref<InstanceType<typeof Menu> | null>(null)
const pendingChecklist = computed(() => (e.value?.checklist ?? []).filter((c: Model) => !c.isCompleted).length)
const kv = computed(() => {
  const x = e.value!
  return [
    ['fields.employeeNumber', x.employeeNumber], ['fields.workEmail', x.workEmail], ['fields.mobilePhone', x.mobilePhone], ['fields.legalEntityId', x.legalEntityName],
    ['fields.departmentId', x.departmentName], ['fields.branchId', x.branchName], ['fields.gradeId', x.gradeName], ['fields.managerId', x.managerName],
    ['fields.functionalManagerId', x.functionalManagerName],
    ['fields.hireDate', fmtDate(x.hireDate)], ['fields.yearsOfService', fmtNumber(x.yearsOfService, 1)], ['fields.employmentType', t(`enums.EmploymentType.${x.employmentType}`)],
    ['fields.probationEndDate', fmtDate(x.probationEndDate)], ['fields.lastWorkingDate', fmtDate(x.lastWorkingDate)],
    ...dimDefs.value.map(f => [f.label!, (f.options as { value: unknown; label: string }[]).find(o => o.value === x.dimensions?.[f.key.slice(4)])?.label])
  ].filter(([, v]) => v) as [string, string][]
})
const personalKv = computed(() => {
  const m = { ...personalModel(e.value!), ...cfValues.value }
  return [...personalFields, ...cfFields.value].map(f => [f, m[f.key]] as const).filter(([, v]) => v !== null && v !== undefined && v !== '')
})
const display = (f: FieldDef, v: unknown) => {
  if (f.type === 'date') return fmtDate(v as string)
  if (f.type === 'bool') return v ? t('common.yes') : t('common.no')
  if (typeof f.options === 'string' && f.options.startsWith('enum:')) return t(`enums.${f.options.slice(5)}.${v}`)
  return Array.isArray(v) ? v.join(', ') : String(v)
}
const fieldLabel = (f: FieldDef) => (f.label ? (f.label.includes('.') ? t(f.label) : f.label) : t(`fields.${f.key}`))
</script>

<template>
  <div>
    <Skeleton v-if="!e" height="12rem" class="mb-4" />
    <template v-else>
      <div class="hcm-card mb-4 flex flex-wrap items-center gap-4">
        <RouterLink to="/employees" class="text-surface-500 hover:text-primary-600" :aria-label="$t('common.back')"><i class="pi pi-arrow-left rtl:rotate-180" /></RouterLink>
        <label class="group relative cursor-pointer" :class="{ 'pointer-events-none': !can(P.Employees.Edit) }">
          <Avatar :image="e.photoUrl ?? undefined" :label="e.photoUrl ? undefined : initials(e.displayName)" shape="circle" class="!h-20 !w-20 !bg-primary-100 !text-2xl !text-primary-700" />
          <span class="absolute inset-0 hidden items-center justify-center rounded-full bg-black/40 text-white group-hover:flex"><i class="pi pi-camera" /></span>
          <input type="file" accept="image/*" class="hidden" @change="uploadPhoto" />
        </label>
        <div class="min-w-0 flex-1">
          <h1 class="text-xl font-semibold">{{ e.displayName }} <span v-if="e.name.nativeFullName" class="ms-2 text-base font-normal text-surface-500">{{ e.name.nativeFullName }}</span></h1>
          <p class="text-surface-600 dark:text-surface-300">{{ e.jobTitle }} · {{ e.departmentName }}</p>
          <div class="mt-1 flex flex-wrap items-center gap-2"><StatusTag :value="e.status" enum-name="EmploymentStatus" /><Tag :value="e.employeeNumber" severity="secondary" /><Tag :value="e.countryCode" severity="secondary" /></div>
        </div>
        <div class="flex gap-2">
          <Button v-if="can(P.Employees.Edit)" :label="$t('common.edit')" icon="pi pi-pencil" outlined @click="editPersonal" />
          <Button icon="pi pi-ellipsis-v" outlined :aria-label="$t('common.actions')" @click="ev => menu?.toggle(ev)" />
          <Menu ref="menu" :model="actions" popup />
        </div>
      </div>
      <Message v-if="e.status === 'OnNotice'" severity="warn" :closable="false" class="mb-4">{{ $t('employees.onNotice', { date: fmtDate(e.lastWorkingDate), type: $t(`enums.TerminationType.${e.terminationType}`) }) }}</Message>

      <Tabs v-model:value="tab" scrollable>
        <TabList>
          <Tab value="personal">{{ $t('employees.tabPersonal') }}</Tab><Tab value="job">{{ $t('employees.tabJob') }}</Tab>
          <Tab v-if="!e.salaryMasked" value="salary">{{ $t('employees.tabSalary') }}</Tab><Tab value="documents">{{ $t('employees.tabDocuments') }}</Tab>
          <Tab v-if="!e.bankMasked || e.bankAccounts.length" value="bank">{{ $t('employees.tabBank') }}</Tab><Tab value="family">{{ $t('employees.tabFamily') }}</Tab>
          <Tab value="contracts">{{ $t('employees.tabContracts') }}</Tab>
          <Tab value="checklist">{{ $t('employees.tabChecklist') }}<Tag v-if="pendingChecklist" :value="pendingChecklist" severity="warn" class="ms-2 !text-[10px]" /></Tab>
          <Tab v-if="can(P.Employees.Terminate)" value="eos">{{ $t('employees.tabEndOfService') }}</Tab>
        </TabList>
        <TabPanels class="!px-0">
          <TabPanel value="personal">
            <div class="grid gap-4 lg:grid-cols-2">
              <div class="hcm-card"><h3 class="mb-3 font-semibold">{{ $t('employees.employment') }}</h3>
                <dl class="grid grid-cols-2 gap-x-4 gap-y-3 text-sm"><template v-for="[k, v] in kv" :key="k"><dt class="text-surface-500">{{ k.startsWith('fields.') ? $t(k) : k }}</dt><dd class="font-medium">{{ v }}</dd></template></dl>
              </div>
              <div class="hcm-card"><h3 class="mb-3 font-semibold">{{ $t('employees.personal') }}</h3>
                <dl class="grid grid-cols-2 gap-x-4 gap-y-3 text-sm"><template v-for="[f, v] in personalKv" :key="f.key"><dt class="text-surface-500">{{ fieldLabel(f) }}</dt><dd class="font-medium break-words">{{ display(f, v) }}</dd></template></dl>
              </div>
            </div>
          </TabPanel>
          <TabPanel value="job">
            <div class="hcm-card">
              <div class="mb-3 flex justify-between"><h3 class="font-semibold">{{ $t('employees.jobHistory') }}</h3><span class="flex gap-2"><Button v-if="can(P.Employees.Edit) && dimDefs.length" :label="$t('employees.editDimensions')" icon="pi pi-th-large" size="small" outlined @click="editDimensions" /><Button v-if="can(P.Employees.Transfer, P.Employees.Promote)" :label="$t('employees.changeJob')" icon="pi pi-briefcase" size="small" @click="changeJob" /></span></div>
              <Timeline :value="e.jobHistory" class="customized-timeline">
                <template #content="{ item }">
                  <div class="mb-4"><p class="font-medium">{{ item.jobTitle }} <Tag :value="$t(`enums.JobChangeReason.${item.reason}`)" severity="secondary" class="ms-1 !text-[10px]" /></p>
                    <p class="text-sm text-surface-500">{{ item.departmentName }} · {{ item.legalEntityName }}<template v-if="item.gradeName"> · {{ item.gradeName }}</template><template v-if="item.managerName"> · {{ $t('fields.managerId') }}: {{ item.managerName }}</template></p>
                    <p class="text-xs text-surface-400">{{ fmtDate(item.effectiveFrom) }} – {{ item.effectiveTo ? fmtDate(item.effectiveTo) : $t('common.present') }}</p>
                    <p v-if="item.notes" class="text-xs italic text-surface-500">{{ item.notes }}</p></div>
                </template>
              </Timeline>
            </div>
            <div v-if="assignments.length || (can(P.Employees.Transfer) && !['OnNotice', 'Terminated'].includes(e.status))" class="hcm-card mt-4">
              <div class="mb-3 flex justify-between"><div><h3 class="font-semibold">{{ $t('employees.secondaryAssignments') }}</h3><p class="text-xs text-surface-500">{{ $t('hints.secondaryAssignments') }}</p></div>
                <Button v-if="can(P.Employees.Transfer) && !['OnNotice', 'Terminated'].includes(e.status)" :label="$t('employees.addAssignment')" icon="pi pi-plus" size="small" @click="editAssignment()" /></div>
              <DataTable :value="assignments" size="small">
                <template #empty>{{ $t('common.nothingHere') }}</template>
                <Column :header="$t('fields.hostLegalEntityId')"><template #body="{ data }">{{ data.legalEntityName }}<Tag v-if="!data.isActive" :value="$t('common.inactive')" severity="secondary" class="ms-1 !text-[10px]" /></template></Column>
                <Column :header="$t('fields.kind')"><template #body="{ data }">{{ $t(`enums.AssignmentKind.${data.kind}`) }}</template></Column>
                <Column :header="$t('fields.jobTitle')"><template #body="{ data }">{{ data.jobTitle }}<p v-if="data.departmentName || data.managerName" class="text-xs text-surface-500">{{ [data.departmentName, data.managerName].filter(Boolean).join(' · ') }}</p></template></Column>
                <Column :header="$t('fields.startDate')"><template #body="{ data }">{{ fmtDate(data.startDate) }} – {{ data.endDate ? fmtDate(data.endDate) : $t('common.present') }}</template></Column>
                <Column :header="$t('fields.fte')"><template #body="{ data }">{{ fmtNumber(data.fte) }}</template></Column>
                <Column :header="$t('fields.paidBy')"><template #body="{ data }">{{ data.paidByHost ? $t('employees.paidByHost') : data.rechargePercent > 0 ? $t('employees.rechargedPercent', { n: fmtNumber(data.rechargePercent) }) : $t('employees.paidByHome') }}</template></Column>
                <Column v-if="can(P.Employees.Transfer)" body-class="text-end whitespace-nowrap"><template #body="{ data }">
                  <Button icon="pi pi-pencil" text rounded size="small" :aria-label="$t('common.edit')" @click="editAssignment(data)" />
                  <Button v-if="data.isActive" icon="pi pi-stop-circle" text rounded size="small" :aria-label="$t('employees.endAssignment')" @click="endAssignment(data)" />
                  <Button icon="pi pi-trash" text rounded size="small" severity="danger" :aria-label="$t('common.delete')" @click="deleteAssignment(data)" />
                </template></Column>
              </DataTable>
            </div>
            <CostAllocationCard v-if="session.can(P.Payroll.View) || session.can(P.Payroll.StructureManage)" :employee-id="id" :can-edit="session.can(P.Payroll.StructureManage)" class="mt-4" />
          </TabPanel>
          <TabPanel value="salary">
            <div class="hcm-card">
              <div class="mb-3 flex justify-between"><h3 class="font-semibold">{{ $t('employees.salaryHistory') }}</h3><Button v-if="can(P.Employees.SalaryEdit)" :label="$t('employees.changeSalary')" icon="pi pi-money-bill" size="small" @click="changeSalary" /></div>
              <div v-for="s in e.salaryHistory" :key="s.id" class="mb-3 rounded-lg border border-surface-200 p-3 dark:border-surface-700">
                <div class="flex flex-wrap items-center justify-between gap-2">
                  <span class="font-medium">{{ fmtMoney(s.monthlyGross, s.currency) }} <span class="text-sm font-normal text-surface-500">/ {{ $t('common.month') }}</span></span>
                  <span class="text-sm text-surface-500">{{ $t(`enums.SalaryChangeReason.${s.reason}`) }} · {{ fmtDate(s.effectiveFrom) }} – {{ s.effectiveTo ? fmtDate(s.effectiveTo) : $t('common.present') }}</span>
                </div>
                <div class="mt-2 flex flex-wrap gap-2 text-xs"><span v-for="c in s.components" :key="c.code" class="rounded bg-surface-100 px-2 py-1 dark:bg-surface-800">{{ c.name ?? c.code }}: {{ fmtMoney(c.amount, s.currency) }}</span></div>
              </div>
              <p v-if="!e.salaryHistory.length" class="text-sm text-surface-500">{{ $t('common.nothingHere') }}</p>
            </div>
          </TabPanel>
          <TabPanel value="documents">
            <div class="hcm-card">
              <div class="mb-3 flex justify-end"><Button v-if="can(P.Employees.DocumentManage)" :label="$t('employees.addDocument')" icon="pi pi-plus" size="small" @click="addDocument()" /></div>
              <DataTable :value="e.documents" size="small">
                <template #empty>{{ $t('common.nothingHere') }}</template>
                <Column field="documentType" :header="$t('fields.documentType')" />
                <Column :header="$t('fields.number')"><template #body="{ data }"><span dir="ltr">{{ data.number }}</span></template></Column>
                <Column field="issuingCountry" :header="$t('fields.issuingCountry')" />
                <Column :header="$t('fields.issueDate')"><template #body="{ data }">{{ fmtDate(data.issueDate) }}</template></Column>
                <Column :header="$t('fields.expiryDate')"><template #body="{ data }">{{ fmtDate(data.expiryDate) }}<Tag v-if="data.isExpired" :value="$t('documents.expired')" severity="danger" class="ms-1 !text-[10px]" /><Tag v-else-if="data.daysToExpiry !== null && data.daysToExpiry <= 60" :value="$t('documents.expiresIn', { days: data.daysToExpiry })" severity="warn" class="ms-1 !text-[10px]" /></template></Column>
                <Column body-class="text-end whitespace-nowrap"><template #body="{ data }">
                  <Button v-if="data.fileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="download(data.fileId)" />
                  <template v-if="can(P.Employees.DocumentManage)"><Button icon="pi pi-pencil" text rounded :aria-label="$t('common.edit')" @click="addDocument(data)" /><Button icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="remove(`/documents/${data.id}`)" /></template>
                </template></Column>
              </DataTable>
            </div>
          </TabPanel>
          <TabPanel value="bank">
            <div class="hcm-card">
              <div class="mb-3 flex justify-end"><Button v-if="can(P.Employees.BankEdit)" :label="$t('employees.addBankAccount')" icon="pi pi-plus" size="small" @click="addBank" /></div>
              <DataTable :value="e.bankAccounts" size="small">
                <template #empty>{{ $t('common.nothingHere') }}</template>
                <Column field="bankName" :header="$t('fields.bankName')" />
                <Column field="accountName" :header="$t('fields.accountName')" />
                <Column :header="$t('fields.accountNumber')"><template #body="{ data }"><span dir="ltr">{{ data.accountNumber }}</span></template></Column>
                <Column :header="$t('fields.iban')"><template #body="{ data }"><span dir="ltr">{{ data.iban }}</span></template></Column>
                <Column field="currency" :header="$t('fields.currency')" />
                <Column><template #body="{ data }"><Tag v-if="data.isPrimary" :value="$t('employees.primary')" severity="success" /></template></Column>
                <Column v-if="can(P.Employees.BankEdit)" body-class="text-end whitespace-nowrap"><template #body="{ data }">
                  <Button v-if="!data.isPrimary" icon="pi pi-star" text rounded v-tooltip="$t('employees.makePrimary')" @click="post(`/bank-accounts/${data.id}`, { accountId: data.id, remove: false })" />
                  <Button icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="post(`/bank-accounts/${data.id}`, { accountId: data.id, remove: true }, 'common.confirmDelete')" />
                </template></Column>
              </DataTable>
            </div>
          </TabPanel>
          <TabPanel value="family">
            <div class="hcm-card">
              <div class="mb-3 flex justify-end"><Button v-if="can(P.Employees.Edit)" :label="$t('employees.addDependent')" icon="pi pi-plus" size="small" @click="addDependent" /></div>
              <DataTable :value="e.dependents" size="small">
                <template #empty>{{ $t('common.nothingHere') }}</template>
                <Column field="name" :header="$t('fields.name')" />
                <Column :header="$t('fields.relation')"><template #body="{ data }">{{ $t(`enums.DependentRelation.${data.relation}`) }}</template></Column>
                <Column :header="$t('fields.dateOfBirth')"><template #body="{ data }">{{ fmtDate(data.dateOfBirth) }}</template></Column>
                <Column field="nationality" :header="$t('fields.nationality')" />
                <Column :header="$t('fields.isInsured')"><template #body="{ data }"><i v-if="data.isInsured" class="pi pi-check text-green-600" /></template></Column>
                <Column v-if="can(P.Employees.Edit)" body-class="text-end"><template #body="{ data }"><Button icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="remove(`/dependents/${data.id}`)" /></template></Column>
              </DataTable>
            </div>
          </TabPanel>
          <TabPanel value="contracts">
            <div class="hcm-card">
              <div class="mb-3 flex justify-end"><Button v-if="can(P.Employees.Edit)" :label="$t('employees.addContract')" icon="pi pi-plus" size="small" @click="addContract" /></div>
              <DataTable :value="e.contracts" size="small">
                <template #empty>{{ $t('common.nothingHere') }}</template>
                <Column field="contractNumber" :header="$t('fields.contractNumber')" />
                <Column :header="$t('fields.contractType')"><template #body="{ data }">{{ $t(`enums.ContractType.${data.contractType}`) }}</template></Column>
                <Column :header="$t('fields.employmentType')"><template #body="{ data }">{{ $t(`enums.EmploymentType.${data.employmentType}`) }}</template></Column>
                <Column :header="$t('fields.effectiveFrom')"><template #body="{ data }">{{ fmtDate(data.effectiveFrom) }}</template></Column>
                <Column :header="$t('fields.effectiveTo')"><template #body="{ data }">{{ fmtDate(data.effectiveTo) || '—' }}</template></Column>
                <Column field="noticePeriodDays" :header="$t('fields.noticePeriodDays')" />
                <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.documentFileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="download(data.documentFileId)" /></template></Column>
              </DataTable>
            </div>
          </TabPanel>
          <TabPanel value="checklist">
            <div class="hcm-card">
              <div class="mb-3 flex justify-end"><Button v-if="can(P.Employees.Edit)" :label="$t('employees.addChecklistItem')" icon="pi pi-plus" size="small" @click="addChecklist" /></div>
              <div v-for="kind in ['Onboarding', 'Offboarding']" :key="kind">
                <template v-if="e.checklist.some((c: Model) => c.kind === kind)">
                  <h4 class="mb-2 mt-3 text-sm font-semibold text-surface-500">{{ $t(`enums.ChecklistKind.${kind}`) }}</h4>
                  <label v-for="c in e.checklist.filter((x: Model) => x.kind === kind)" :key="c.id" class="flex cursor-pointer items-start gap-3 border-b border-surface-100 py-2 dark:border-surface-800">
                    <Checkbox :model-value="c.isCompleted" binary :disabled="!can(P.Employees.Edit)" @update:model-value="toggleChecklist(c)" />
                    <span class="flex-1"><span :class="c.isCompleted ? 'text-surface-400 line-through' : ''">{{ c.title }}</span>
                      <Tag v-if="c.isBlocking" :value="$t('employees.blocking')" severity="danger" class="ms-2 !text-[10px]" />
                      <span class="block text-xs text-surface-500"><template v-if="c.ownerRole">{{ c.ownerRole }} · </template><template v-if="c.dueDate">{{ $t('workflow.due', { at: fmtDate(c.dueDate) }) }}</template><template v-if="c.completedAt"> · {{ $t('employees.completedBy', { by: c.completedBy, at: fmtDate(c.completedAt) }) }}</template></span>
                    </span>
                  </label>
                </template>
              </div>
              <p v-if="!e.checklist.length" class="text-sm text-surface-500">{{ $t('common.nothingHere') }}</p>
            </div>
          </TabPanel>
          <TabPanel value="eos">
            <div class="hcm-card max-w-2xl">
              <h3 class="mb-1 font-semibold">{{ $t('employees.eosEstimate') }}</h3><p class="mb-3 text-sm text-surface-500">{{ $t('employees.eosHint') }}</p>
              <DynamicForm :fields="[{ key: 'asOf', type: 'date', required: true }, { key: 'terminationType', type: 'select', options: 'enum:TerminationType', required: true }]" :model="eosInput" />
              <Button class="mt-3" :label="$t('employees.calculate')" icon="pi pi-calculator" @click="estimate" />
              <div v-if="eos" class="mt-4 space-y-2 text-sm">
                <div class="flex justify-between"><span>{{ $t('employees.serviceYears') }}</span><span class="font-medium">{{ fmtNumber(eos.serviceYears, 2) }}</span></div>
                <div class="flex justify-between"><span>{{ $t('employees.gratuity') }}</span><span class="font-medium">{{ fmtMoney(eos.amount, eos.currency) }}</span></div>
                <div class="flex justify-between"><span>{{ $t('employees.leaveEncashment', { days: fmtNumber(eos.leaveEncashmentDays, 1) }) }}</span><span class="font-medium">{{ fmtMoney(eos.leaveEncashmentAmount, eos.currency) }}</span></div>
                <div class="flex justify-between border-t border-surface-200 pt-2 text-base font-semibold dark:border-surface-700"><span>{{ $t('common.total') }}</span><span>{{ fmtMoney(eos.total, eos.currency) }}</span></div>
                <pre class="whitespace-pre-wrap rounded bg-surface-50 p-3 text-xs text-surface-600 dark:bg-surface-800 dark:text-surface-300">{{ eos.breakdown }}</pre>
              </div>
            </div>
          </TabPanel>
        </TabPanels>
      </Tabs>
    </template>

    <Dialog :visible="!!editor" modal :header="editor?.title" :style="{ width: editor?.width ?? '34rem' }" :breakpoints="{ '768px': '96vw' }" @update:visible="v => !v && (editor = null)">
      <template v-if="editor">
        <DynamicForm :fields="editor.fields" :model="editor.model" />
        <div v-if="editor.extra === 'salary'" class="mt-4 border-t border-surface-200 pt-4 dark:border-surface-700">
          <h4 class="mb-2 text-sm font-semibold">{{ $t('employees.salaryComponents') }}</h4>
          <SalaryLines v-model="salaryLines" :currency="editor.model.currency" />
        </div>
      </template>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="editor = null" /><Button :label="$t('common.save')" :loading="saving" :disabled="!editorValid" @click="runEditor" /></template>
    </Dialog>
  </div>
</template>
