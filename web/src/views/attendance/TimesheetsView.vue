<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import Tag from 'primevue/tag'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import { fmtDate, fmtNumber, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

interface Entry { date: string; project: string; task: string | null; hours: number; notes: string | null }
interface Sheet { id: string; weekStart: string; isSubmitted: boolean; isApproved: boolean; totalHours: number; entries: Entry[] }
interface Row { project: string; task: string; hours: (number | null)[] }
const notify = useNotify()
const session = useSession()
const tab = ref('mine')
const monday = (d: Date) => { const x = new Date(d); x.setDate(x.getDate() - ((x.getDay() + 6) % 7)); return x }
const week = ref(monday(new Date()))
const dates = computed(() => Array.from({ length: 7 }, (_, i) => { const d = new Date(week.value); d.setDate(d.getDate() + i); return d }))
const sheet = ref<Sheet | null>(null)
const rows = ref<Row[]>([])
const locked = computed(() => !!sheet.value?.isSubmitted)
async function load() {
  sheet.value = await http.get<Sheet | null>(`/me/timesheets/${isoDate(week.value)}`).catch(() => null)
  const map = new Map<string, Row>()
  for (const e of sheet.value?.entries ?? []) {
    const key = `${e.project}|${e.task ?? ''}`
    if (!map.has(key)) map.set(key, { project: e.project, task: e.task ?? '', hours: Array(7).fill(null) })
    map.get(key)!.hours[dates.value.findIndex(d => isoDate(d) === e.date)] = e.hours
  }
  rows.value = map.size ? [...map.values()] : [{ project: '', task: '', hours: Array(7).fill(null) }]
}
onMounted(() => { load(); if (session.can(P.Attendance.TimesheetApprove)) loadTeam() })
function shift(n: number) { const d = new Date(week.value); d.setDate(d.getDate() + 7 * n); week.value = d; load() }
const dayTotal = (i: number) => rows.value.reduce((s, r) => s + (r.hours[i] ?? 0), 0)
const total = computed(() => dates.value.reduce((s, _, i) => s + dayTotal(i), 0))
async function save(submit: boolean) {
  if (rows.value.some(r => !r.project && r.hours.some(h => h))) { notify.error(new Error('attendance.projectRequired')); return }
  const entries = rows.value.filter(r => r.project).flatMap(r => r.hours.map((h, i) => ({ date: isoDate(dates.value[i]), project: r.project, task: r.task || null, hours: h ?? 0, notes: null })))
  if (submit && !(await notify.ask('attendance.confirmSubmitTimesheet'))) return
  const ok = await notify.attempt(() => http.put(`/me/timesheets/${isoDate(week.value)}`, { entries, submit }), submit ? 'attendance.timesheetSubmitted' : 'common.saved')
  if (ok !== undefined) load()
}

// Team approvals
const team = ref<(Sheet & { employeeName: string })[]>([])
const pendingOnly = ref(true)
async function loadTeam() { team.value = await http.get<typeof team.value>('/attendance/timesheets', { pendingOnly: pendingOnly.value }).catch(() => []) }
async function decide(s: Sheet, approve: boolean) {
  const ok = await notify.attempt(() => http.post(`/attendance/timesheets/${s.id}/decision`, { approve }), approve ? 'workflow.approved' : 'attendance.timesheetReopened')
  if (ok !== undefined) loadTeam()
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.timesheets')" />
    <Tabs v-model:value="tab">
      <TabList><Tab value="mine">{{ $t('attendance.myTimesheet') }}</Tab><Tab v-if="session.can(P.Attendance.TimesheetApprove)" value="team">{{ $t('attendance.teamTimesheets') }}</Tab></TabList>
      <TabPanels class="!px-0">
        <TabPanel value="mine">
          <div class="mb-3 flex flex-wrap items-center justify-between gap-2">
            <div class="flex items-center gap-1">
              <Button icon="pi pi-chevron-left" text rounded class="rtl:rotate-180" :aria-label="$t('common.previous')" @click="shift(-1)" />
              <span class="font-medium">{{ fmtDate(dates[0]) }} – {{ fmtDate(dates[6]) }}</span>
              <Button icon="pi pi-chevron-right" text rounded class="rtl:rotate-180" :aria-label="$t('common.next')" @click="shift(1)" />
              <Tag v-if="sheet?.isApproved" :value="$t('enums.WorkflowStatus.Approved')" severity="success" />
              <Tag v-else-if="sheet?.isSubmitted" :value="$t('enums.WorkflowStatus.Submitted')" severity="info" />
            </div>
            <div v-if="!locked" class="flex gap-2">
              <Button :label="$t('common.save')" outlined @click="save(false)" /><Button :label="$t('common.submit')" icon="pi pi-send" :disabled="!total" @click="save(true)" />
            </div>
          </div>
          <div class="hcm-card overflow-x-auto !p-0">
            <table class="w-full text-sm">
              <thead class="bg-surface-50 dark:bg-surface-800">
                <tr><th class="p-2 text-start">{{ $t('fields.project') }}</th><th class="p-2 text-start">{{ $t('fields.task') }}</th>
                  <th v-for="d in dates" :key="d.getTime()" class="w-20 p-2 text-center">{{ fmtDate(d, { weekday: 'short', day: 'numeric' }) }}</th><th class="w-16 p-2">{{ $t('common.total') }}</th><th class="w-10" /></tr>
              </thead>
              <tbody>
                <tr v-for="(r, ri) in rows" :key="ri" class="border-t border-surface-100 dark:border-surface-800">
                  <td class="p-1"><InputText v-model="r.project" :disabled="locked" class="w-full min-w-32" size="small" /></td>
                  <td class="p-1"><InputText v-model="r.task" :disabled="locked" class="w-full min-w-28" size="small" /></td>
                  <td v-for="(_, i) in dates" :key="i" class="p-1"><InputNumber v-model="r.hours[i]" :disabled="locked" :min="0" :max="24" :max-fraction-digits="2" size="small" input-class="w-16 text-center" /></td>
                  <td class="p-2 text-center font-medium">{{ fmtNumber(r.hours.reduce((s: number, h) => s + (h ?? 0), 0), 1) }}</td>
                  <td><Button v-if="!locked" icon="pi pi-times" text rounded size="small" severity="secondary" :aria-label="$t('common.delete')" @click="rows.splice(ri, 1)" /></td>
                </tr>
              </tbody>
              <tfoot class="border-t border-surface-200 font-semibold dark:border-surface-700">
                <tr><td class="p-2" colspan="2"><Button v-if="!locked" :label="$t('attendance.addRow')" icon="pi pi-plus" text size="small" @click="rows.push({ project: '', task: '', hours: Array(7).fill(null) })" /></td>
                  <td v-for="(_, i) in dates" :key="i" class="p-2 text-center">{{ fmtNumber(dayTotal(i), 1) }}</td><td class="p-2 text-center">{{ fmtNumber(total, 1) }}</td><td /></tr>
              </tfoot>
            </table>
          </div>
        </TabPanel>
        <TabPanel value="team">
          <label class="mb-3 flex items-center gap-2 text-sm"><input v-model="pendingOnly" type="checkbox" @change="loadTeam" /> {{ $t('attendance.pendingOnly') }}</label>
          <DataTable :value="team" size="small" data-key="id">
            <template #empty>{{ $t('common.nothingHere') }}</template>
            <Column field="employeeName" :header="$t('fields.employee')" />
            <Column :header="$t('fields.week')"><template #body="{ data }">{{ fmtDate(data.weekStart) }}</template></Column>
            <Column :header="$t('fields.hours')"><template #body="{ data }">{{ fmtNumber(data.totalHours, 1) }}</template></Column>
            <Column :header="$t('fields.projects')"><template #body="{ data }">{{ [...new Set(data.entries.filter((e: Entry) => e.hours).map((e: Entry) => e.project))].join(', ') }}</template></Column>
            <Column :header="$t('fields.status')"><template #body="{ data }"><Tag :value="data.isApproved ? $t('enums.WorkflowStatus.Approved') : $t('enums.WorkflowStatus.Submitted')" :severity="data.isApproved ? 'success' : 'info'" /></template></Column>
            <Column body-class="text-end whitespace-nowrap">
              <template #body="{ data }">
                <Button v-if="!data.isApproved" icon="pi pi-check" text rounded severity="success" :aria-label="$t('workflow.approve')" @click="decide(data, true)" />
                <Button icon="pi pi-replay" text rounded severity="secondary" v-tooltip="$t('attendance.reopen')" @click="decide(data, false)" />
              </template>
            </Column>
          </DataTable>
        </TabPanel>
      </TabPanels>
    </Tabs>
  </div>
</template>
