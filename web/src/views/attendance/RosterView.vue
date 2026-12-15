<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import MultiSelect from 'primevue/multiselect'
import PageHeader from '@/components/PageHeader.vue'
import FieldInput from '@/components/FieldInput.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { EmployeeLite } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, initials, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

interface Entry { id: string; employeeId: string; employeeName: string; shiftId: string; shiftName: string; color: string; effectiveFrom: string; effectiveTo: string | null }
const notify = useNotify()
const session = useSession()
const monday = (d: Date) => { const x = new Date(d); x.setDate(x.getDate() - ((x.getDay() + 6) % 7)); return x }
const start = ref(monday(new Date()))
const span = 14
const dates = computed(() => Array.from({ length: span }, (_, i) => { const d = new Date(start.value); d.setDate(d.getDate() + i); return d }))
const departmentId = ref<string | null>(null)
const entries = ref<Entry[]>([])
async function load() {
  entries.value = (await notify.attempt(() => http.get<Entry[]>('/attendance/roster', { from: isoDate(dates.value[0]), to: isoDate(dates.value[span - 1]), departmentId: departmentId.value }))) ?? []
}
onMounted(load)
function shift(n: number) { const d = new Date(start.value); d.setDate(d.getDate() + 7 * n); start.value = d; load() }
const people = computed(() => {
  const m = new Map<string, { id: string; name: string; items: Entry[] }>()
  for (const e of entries.value) { if (!m.has(e.employeeId)) m.set(e.employeeId, { id: e.employeeId, name: e.employeeName, items: [] }); m.get(e.employeeId)!.items.push(e) }
  return [...m.values()].sort((a, b) => a.name.localeCompare(b.name))
})
const at = (p: { items: Entry[] }, d: Date) => { const iso = isoDate(d)!; return p.items.filter(e => e.effectiveFrom <= iso && (!e.effectiveTo || e.effectiveTo >= iso)).sort((a, b) => b.effectiveFrom.localeCompare(a.effectiveFrom))[0] }

const dialog = ref(false)
const model = ref<Model>({})
const picked = ref<EmployeeLite[]>([])
const candidates = ref<EmployeeLite[]>([])
async function searchEmployees(e: { value: string }) { candidates.value = await http.get<EmployeeLite[]>('/employees/search', { search: e.value, take: 30 }).catch(() => []) }
const fields: FieldDef[] = [{ key: 'shiftId', type: 'select', options: 'shifts', required: true, span: 2 }, { key: 'from', type: 'date', required: true }, { key: 'to', type: 'date' }, { key: 'notes', type: 'text', span: 2 }]
function open() { model.value = { from: isoDate(new Date()) }; picked.value = []; dialog.value = true; searchEmployees({ value: '' }) }
async function assign() {
  const n = await notify.attempt(() => http.post<number>('/attendance/roster', { ...model.value, employeeIds: picked.value.map(p => p.id) }))
  if (n !== undefined) { notify.success('attendance.rosterAssigned', { count: n }); dialog.value = false; load() }
}
const deptField: FieldDef = { key: 'departmentId', type: 'select', options: 'departments' }
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.roster')">
      <FieldInput v-model="departmentId" :field="deptField" class="w-52" @update:model-value="load" />
      <div class="flex items-center">
        <Button icon="pi pi-chevron-left" text rounded class="rtl:rotate-180" :aria-label="$t('common.previous')" @click="shift(-1)" />
        <span class="text-sm font-medium">{{ fmtDate(dates[0]) }} – {{ fmtDate(dates[span - 1]) }}</span>
        <Button icon="pi pi-chevron-right" text rounded class="rtl:rotate-180" :aria-label="$t('common.next')" @click="shift(1)" />
      </div>
      <Button v-if="session.can(P.Attendance.RosterManage)" :label="$t('attendance.assignShift')" icon="pi pi-plus" @click="open" />
    </PageHeader>
    <div class="hcm-card overflow-x-auto !p-0">
      <table class="w-full border-collapse text-xs">
        <thead><tr>
          <th class="sticky start-0 min-w-44 bg-surface-0 p-2 text-start dark:bg-surface-900">{{ $t('fields.employee') }}</th>
          <th v-for="d in dates" :key="d.getTime()" class="min-w-16 p-1 text-center font-normal"><div class="text-surface-400">{{ fmtDate(d, { weekday: 'short' }) }}</div><div class="font-semibold">{{ d.getDate() }}</div></th>
        </tr></thead>
        <tbody>
          <tr v-if="!people.length"><td :colspan="span + 1" class="p-8 text-center text-surface-500">{{ $t('attendance.rosterEmpty') }}</td></tr>
          <tr v-for="p in people" :key="p.id" class="border-t border-surface-100 dark:border-surface-800">
            <td class="sticky start-0 bg-surface-0 p-2 dark:bg-surface-900"><span class="flex items-center gap-2"><span class="flex h-6 w-6 items-center justify-center rounded-full bg-primary-100 text-[10px] font-semibold text-primary-700">{{ initials(p.name) }}</span>{{ p.name }}</span></td>
            <td v-for="d in dates" :key="d.getTime()" class="p-0.5">
              <div v-if="at(p, d)" class="truncate rounded px-1 py-1 text-center text-[10px] font-medium text-white" :style="{ background: at(p, d)!.color }" :title="at(p, d)!.shiftName">{{ at(p, d)!.shiftName }}</div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <Dialog v-model:visible="dialog" modal :header="$t('attendance.assignShift')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }">
      <label class="hcm-label">{{ $t('fields.employees') }}</label>
      <MultiSelect v-model="picked" :options="candidates" option-label="displayName" filter :filter-placeholder="$t('common.search')" display="chip" class="mb-3 w-full" @filter="searchEmployees" />
      <DynamicForm :fields="fields" :model="model" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = false" /><Button :label="$t('attendance.assign')" :disabled="!picked.length || !model.shiftId || !model.from" @click="assign" /></template>
    </Dialog>
  </div>
</template>
