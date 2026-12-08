<script setup lang="ts">
import { computed, ref } from 'vue'
import Button from 'primevue/button'
import Message from 'primevue/message'
import ProgressBar from 'primevue/progressbar'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Tag from 'primevue/tag'
import PageHeader from '@/components/PageHeader.vue'
import { http, ApiError } from '@/api/http'
import { exportCsv, parseCsv } from '@/utils/csv'
import { resolveOptions, type Option } from '@/resources/options'

/** Bulk hire from CSV: columns use names (legal entity, department…) which are resolved to ids before posting each row. */
const COLUMNS = ['employeeNumber', 'firstName', 'middleName', 'lastName', 'workEmail', 'mobilePhone', 'dateOfBirth', 'gender', 'nationality', 'hireDate', 'employmentType',
  'legalEntity', 'branch', 'department', 'grade', 'managerEmail', 'jobTitle', 'probationMonths', 'contractType', 'contractEndDate', 'noticePeriodDays', 'weeklyHours', 'currency', 'basic', 'housing', 'transport', 'createUserAccount']
const REQUIRED = ['firstName', 'lastName', 'workEmail', 'hireDate', 'legalEntity', 'department', 'jobTitle']
interface Row { line: number; data: Record<string, string>; status: 'pending' | 'ok' | 'error' | 'invalid'; message: string }
const rows = ref<Row[]>([])
const running = ref(false)
const done = ref(0)
const fileName = ref('')
const counts = computed(() => ({ ok: rows.value.filter(r => r.status === 'ok').length, error: rows.value.filter(r => r.status === 'error' || r.status === 'invalid').length }))

function template() {
  exportCsv('employee-import-template', COLUMNS.map(key => ({ key, label: key })), [{
    employeeNumber: '', firstName: 'Sara', middleName: '', lastName: 'Khan', workEmail: 'sara.khan@example.com', mobilePhone: '+971500000000', dateOfBirth: '1992-04-12', gender: 'Female',
    nationality: 'AE', hireDate: new Date().toISOString().slice(0, 10), employmentType: 'FullTime', legalEntity: 'UAE', branch: '', department: 'HR', grade: '', managerEmail: '',
    jobTitle: 'HR Executive', probationMonths: '6', contractType: 'Unlimited', contractEndDate: '', noticePeriodDays: '30', weeklyHours: '40', currency: 'AED', basic: '10000', housing: '4000', transport: '1000', createUserAccount: 'true'
  }])
}
async function onFile(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  ;(e.target as HTMLInputElement).value = ''
  if (!file) return
  fileName.value = file.name
  rows.value = parseCsv(await file.text()).map((data, i) => {
    const missing = REQUIRED.filter(k => !data[k]?.trim())
    return { line: i + 2, data, status: missing.length ? 'invalid' : 'pending', message: missing.length ? `Missing: ${missing.join(', ')}` : '' }
  })
  done.value = 0
}
const find = (opts: Option[], v: string | undefined) => {
  if (!v) return null
  const s = v.trim().toLowerCase()
  return (opts.find(o => o.label.toLowerCase() === s || o.label.toLowerCase().includes(`(${s})`) || o.label.toLowerCase().startsWith(s)) ?.value as string) ?? undefined
}
async function run() {
  running.value = true; done.value = 0
  const [entities, branches, departments, grades] = await Promise.all(['legalEntities', 'branches', 'departments', 'grades'].map(s => resolveOptions(s).catch(() => [] as Option[])))
  for (const r of rows.value) {
    if (r.status !== 'pending' && r.status !== 'error') { done.value++; continue }
    const d = r.data
    try {
      const legalEntityId = find(entities, d.legalEntity), departmentId = find(departments, d.department)
      if (!legalEntityId) throw new Error(`Unknown legal entity '${d.legalEntity}'`)
      if (!departmentId) throw new Error(`Unknown department '${d.department}'`)
      let managerId: string | null = null
      if (d.managerEmail) {
        const m = await http.get<{ id: string; workEmail?: string }[]>('/employees/search', { search: d.managerEmail, take: 1 })
        managerId = m[0]?.id ?? null
      }
      const num = (v: string | undefined, def: number) => (v && !isNaN(Number(v)) ? Number(v) : def)
      const salary = [['BASIC', d.basic], ['HRA', d.housing], ['TRANSPORT', d.transport]].filter(([, a]) => a && Number(a) > 0).map(([c, a]) => ({ componentCode: c, amount: Number(a) }))
      await http.post('/employees', {
        employeeNumber: d.employeeNumber || null, firstName: d.firstName, middleName: d.middleName || null, lastName: d.lastName, nativeFullName: null, workEmail: d.workEmail,
        mobilePhone: d.mobilePhone || null, dateOfBirth: d.dateOfBirth || null, gender: d.gender || 'Unspecified', nationality: d.nationality || null, hireDate: d.hireDate,
        employmentType: d.employmentType || 'FullTime', legalEntityId, branchId: find(branches, d.branch) ?? null, departmentId, teamId: null, positionId: null,
        gradeId: find(grades, d.grade) ?? null, managerId, costCenterId: null, jobTitle: d.jobTitle, probationMonths: num(d.probationMonths, 6), contractType: d.contractType || 'Unlimited',
        contractEndDate: d.contractEndDate || null, noticePeriodDays: num(d.noticePeriodDays, 30), weeklyHours: num(d.weeklyHours, 40), currency: d.currency || 'AED', salary,
        customFieldsJson: null, createUserAccount: (d.createUserAccount ?? 'true').toLowerCase() !== 'false'
      })
      r.status = 'ok'; r.message = ''
    } catch (e) {
      r.status = 'error'
      r.message = e instanceof ApiError && e.errors ? Object.values(e.errors).flat().join(' ') : e instanceof Error ? e.message : String(e)
    }
    done.value++
  }
  running.value = false
}
const exportErrors = () => exportCsv('employee-import-errors', [...COLUMNS, 'error'].map(key => ({ key, label: key })), rows.value.filter(r => r.status !== 'ok').map(r => ({ ...r.data, error: r.message })))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.employeeImport')" :subtitle="$t('employees.importSubtitle')" back="/employees">
      <Button :label="$t('employees.downloadTemplate')" icon="pi pi-download" outlined @click="template" />
    </PageHeader>
    <div class="hcm-card mb-4 flex flex-wrap items-center gap-3">
      <label class="p-button p-component p-button-outlined cursor-pointer"><i class="pi pi-upload me-2" />{{ $t('common.chooseFile') }}<input type="file" accept=".csv,text/csv" class="hidden" @change="onFile" /></label>
      <span v-if="fileName" class="text-sm text-surface-500">{{ fileName }} · {{ $t('employees.rowsFound', { count: rows.length }) }}</span>
      <span class="flex-1" />
      <Button v-if="counts.error && !running" :label="$t('employees.downloadErrors')" icon="pi pi-file-excel" text @click="exportErrors" />
      <Button :label="$t('employees.startImport')" icon="pi pi-play" :loading="running" :disabled="!rows.some(r => r.status === 'pending' || r.status === 'error')" @click="run" />
    </div>
    <Message severity="info" :closable="false" class="mb-4">{{ $t('employees.importHint') }}</Message>
    <ProgressBar v-if="running || done" :value="rows.length ? Math.round((done / rows.length) * 100) : 0" class="mb-2" />
    <p v-if="done && !running" class="mb-4 text-sm">{{ $t('employees.importSummary', { ok: counts.ok, error: counts.error }) }}</p>
    <div v-if="rows.length" class="hcm-card">
      <DataTable :value="rows" size="small" scrollable scroll-height="32rem">
        <Column field="line" header="#" style="width: 4rem" />
        <Column :header="$t('fields.name')"><template #body="{ data }">{{ data.data.firstName }} {{ data.data.lastName }}</template></Column>
        <Column :header="$t('fields.workEmail')"><template #body="{ data }">{{ data.data.workEmail }}</template></Column>
        <Column :header="$t('fields.department')"><template #body="{ data }">{{ data.data.department }}</template></Column>
        <Column :header="$t('fields.status')"><template #body="{ data }"><Tag :value="$t(`employees.importStatus.${data.status}`)" :severity="{ ok: 'success', error: 'danger', invalid: 'warn', pending: 'secondary' }[data.status as string]" /></template></Column>
        <Column field="message" :header="$t('fields.message')" />
      </DataTable>
    </div>
  </div>
</template>
