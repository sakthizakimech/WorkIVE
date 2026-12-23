<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import MultiSelect from 'primevue/multiselect'
import Paginator from 'primevue/paginator'
import Select from 'primevue/select'
import PageHeader from '@/components/PageHeader.vue'
import FieldInput from '@/components/FieldInput.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import SwapList from '@/components/SwapList.vue'
import { ApiError, http } from '@/api/http'
import type { EmployeeLite, RosterBoard, RosterCell, RosterResult, RosterRow, ShiftSwap } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, initials, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

interface ShiftDef { id: string; code: string; name: string; color: string; startTime: string; endTime: string; isActive: boolean }
interface Post { id: string; code: string; name: string; isActive: boolean }

const { t } = useI18n()
const notify = useNotify()
const session = useSession()
const canPlan = computed(() => session.can(P.Attendance.RosterManage))
const monday = (d: Date) => { const x = new Date(d); x.setDate(x.getDate() - ((x.getDay() + 6) % 7)); return x }
const addDays = (d: Date, n: number) => { const x = new Date(d); x.setDate(x.getDate() + n); return x }

// ---- Board ----
const start = ref(monday(new Date()))
const span = ref(14)
const spans = [7, 14, 28, 42].map(d => ({ value: d, label: t('attendance.board.nDays', { n: d }) }))
const departmentId = ref<string | null>(null)
const search = ref('')
const page = ref(1)
const pageSize = 50
const board = ref<RosterBoard | null>(null)
const shifts = ref<ShiftDef[]>([])
const posts = ref<Post[]>([])
const swaps = ref<ShiftSwap[]>([])
const dates = computed(() => Array.from({ length: span.value }, (_, i) => addDays(start.value, i)))
const range = computed(() => ({ from: isoDate(dates.value[0])!, to: isoDate(dates.value[span.value - 1])! }))
const shiftById = computed(() => new Map(shifts.value.map(s => [s.id, s])))
const postById = computed(() => new Map(posts.value.map(p => [p.id, p])))
const activeShifts = computed(() => shifts.value.filter(s => s.isActive))
const deptField: FieldDef = { key: 'departmentId', type: 'select', options: 'departments', placeholder: t('attendance.board.allDepartments') }

async function load() {
  selected.value = new Set()
  board.value = (await notify.attempt(() => http.get<RosterBoard>('/attendance/roster/board', { ...range.value, departmentId: departmentId.value, search: search.value || null, page: page.value, pageSize }))) ?? board.value
}
async function loadSwaps() { if (canPlan.value) swaps.value = await http.get<ShiftSwap[]>('/attendance/roster/swaps').catch(() => []) }
onMounted(async () => {
  const [s, p] = await Promise.allSettled([http.get<ShiftDef[]>('/attendance/shifts'), http.get<Post[]>('/attendance/duty-posts')])
  if (s.status === 'fulfilled') shifts.value = s.value
  if (p.status === 'fulfilled') posts.value = p.value
  load(); loadSwaps()
})
function refilter() { page.value = 1; load() }
function move(weeks: number) { start.value = addDays(start.value, 7 * weeks); load() }

const hhmm = (s?: string | null) => s?.slice(0, 5) ?? ''
const cellText = (c: RosterCell) => c.type === 'Off' ? '–' : shiftById.value.get(c.shiftId ?? '')?.code ?? '?'
function cellTitle(c: RosterCell) {
  const s = shiftById.value.get(c.shiftId ?? '')
  const lines = [c.type === 'Off' ? t('attendance.board.off') : `${c.type === 'OnCall' ? `${t('attendance.board.onCall')}: ` : ''}${s?.name ?? ''} ${hhmm(s?.startTime)}–${hhmm(s?.endTime)}`]
  if (c.postId) lines.push(postById.value.get(c.postId)?.name ?? '')
  if (c.isHoliday) lines.push(t('attendance.board.holiday'))
  if (c.leaveName) lines.push(`${t('attendance.board.leave')}: ${c.leaveName}`)
  if (c.isLocked) lines.push(t('attendance.board.locked'))
  if (c.notes) lines.push(c.notes)
  return [...lines, ...c.breaches.map(b => ruleText(b))].filter(Boolean).join('\n')
}
const ruleText = (b: { rule: string; actual: number; limit: number }) => {
  const h = (m: number) => (b.rule === 'Rest' || b.rule === 'WeeklyHours' ? Math.round(m / 6) / 10 : m)
  return t(`attendance.board.rule.${b.rule}`, { actual: h(b.actual), limit: h(b.limit) })
}

// ---- Selection ----
const selected = ref(new Set<string>())
const keyOf = (id: string, date: string) => `${id}|${date}`
const usable = (c: RosterCell) => c.employed && !c.isLocked
let anchor: { row: string; index: number } | null = null
function toggle(row: RosterRow, index: number, e: MouseEvent) {
  if (!canPlan.value || !usable(row.days[index])) return
  const next = new Set(selected.value)
  if (e.shiftKey && anchor?.row === row.employeeId) {
    for (let i = Math.min(anchor.index, index); i <= Math.max(anchor.index, index); i++) if (usable(row.days[i])) next.add(keyOf(row.employeeId, row.days[i].date))
  } else {
    const k = keyOf(row.employeeId, row.days[index].date)
    if (!next.delete(k)) next.add(k)
  }
  anchor = { row: row.employeeId, index }
  selected.value = next
}
function toggleRow(row: RosterRow) {
  if (!canPlan.value) return
  const keys = row.days.filter(usable).map(d => keyOf(row.employeeId, d.date))
  const next = new Set(selected.value)
  const all = keys.every(k => next.has(k))
  keys.forEach(k => (all ? next.delete(k) : next.add(k)))
  selected.value = next
}
const selectedEmployees = computed(() => { const ids = new Set([...selected.value].map(k => k.split('|')[0])); return (board.value?.rows ?? []).filter(r => ids.has(r.employeeId)) })

// ---- Changes; a blocked rule asks for a reason and tries again ----
const override = ref<{ message: string; reason: string; retry: (reason: string) => Promise<void> } | null>(null)
async function change<T>(fn: (overrideReason: string | null) => Promise<T>, done: (r: T) => void, reason: string | null = null) {
  try {
    const r = await fn(reason)
    override.value = null
    done(r)
    await load()
  } catch (e) {
    if (e instanceof ApiError && ['roster_rules', 'roster_staffing'].includes(e.code ?? '') && session.can(P.Attendance.RosterOverride))
      override.value = { message: e.message, reason: '', retry: r => change(fn, done, r) }
    else notify.error(e)
  }
}
const warnings = ref<string[]>([])
function report(r: RosterResult) {
  warnings.value = r.warnings.map(w => `${w.employeeName}, ${fmtDate(w.date)}: ${ruleText(w)}`)
  notify.success('attendance.board.saved', { count: r.changed })
}
const onCall = ref(false)
const postId = ref<string | null>(null)
function setDays(type: 'Work' | 'Off' | null, shiftId: string | null = null) {
  const days = [...selected.value].map(k => {
    const [employeeId, date] = k.split('|')
    return { employeeId, date, type: type === 'Work' && onCall.value ? 'OnCall' : type, shiftId, postId: type === 'Work' ? postId.value : null, notes: null }
  })
  return change(overrideReason => http.post<RosterResult>('/attendance/roster/days', { days, overrideReason }), report)
}
async function publish() {
  if (!(await notify.ask('attendance.board.publishAsk'))) return
  await change(overrideReason => http.post<{ days: number; employees: number; shortages: string[] }>('/attendance/roster/publish', { ...range.value, departmentId: departmentId.value, overrideReason }), r => {
    warnings.value = r.shortages.map(s => `${t('attendance.board.shortages')}: ${s}`)
    notify.success('attendance.board.published', { days: r.days, employees: r.employees })
  })
}
const discard = () => change(() => http.post('/attendance/roster/discard', { ...range.value, departmentId: departmentId.value }), () => notify.success('attendance.board.discarded'))

// ---- Rotation and copy ----
const patternDialog = ref(false)
const pattern = ref<Model>({})
const patternFields = computed<FieldDef[]>(() => [
  { key: 'patternId', label: 'attendance.board.rotation', type: 'select', required: true, span: 2, options: async () => (await http.get<{ id: string; name: string; isActive: boolean }[]>('/attendance/roster-patterns')).filter(p => p.isActive).map(p => ({ value: p.id, label: p.name })) },
  { key: 'from', type: 'date', required: true }, { key: 'to', type: 'date', required: true },
  { key: 'startDay', label: 'attendance.board.startDay', type: 'number', min: 1 }, { key: 'staggerDays', label: 'attendance.board.stagger', type: 'number', min: 0, hint: 'attendance.board.staggerHint' },
  { key: 'postId', type: 'select', options: 'dutyPosts', span: 2 }
])
function openPattern() { pattern.value = { from: range.value.from, to: range.value.to, startDay: 1, staggerDays: 0 }; patternDialog.value = true }
const applyPattern = () => change(overrideReason => http.post<RosterResult>('/attendance/roster/pattern', { ...pattern.value, employeeIds: selectedEmployees.value.map(r => r.employeeId), overrideReason }), r => { patternDialog.value = false; report(r) })

const copyDialog = ref(false)
const copy = ref<Model>({})
const copyFields: FieldDef[] = [
  { key: 'sourceFrom', label: 'attendance.board.copyFrom', type: 'date', required: true }, { key: 'days', label: 'attendance.board.copyDays', type: 'number', min: 1, max: 28, required: true },
  { key: 'targetFrom', label: 'attendance.board.copyTo', type: 'date', required: true }, { key: 'repeat', label: 'attendance.board.copyRepeat', type: 'number', min: 1, max: 12, required: true }
]
function openCopy() { const n = Math.min(span.value, 28); copy.value = { sourceFrom: range.value.from, days: n, targetFrom: isoDate(addDays(start.value, n)), repeat: 1 }; copyDialog.value = true }
const applyCopy = () => change(overrideReason => http.post<RosterResult>('/attendance/roster/copy', { ...copy.value, departmentId: departmentId.value, overrideReason }), r => { copyDialog.value = false; report(r) })

// ---- Excel ----
const fileInput = ref<HTMLInputElement | null>(null)
const exportFile = () => notify.attempt(() => http.download('/attendance/roster/export', { query: { ...range.value, departmentId: departmentId.value } }))
async function importFile(e: Event) {
  const input = e.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return
  const stored = await notify.attempt(() => http.upload<{ id: string }>('/files', file, { category: 'roster-import' }))
  if (!stored) return
  await change(overrideReason => http.post<{ changed: number; errors: string[]; warnings: RosterResult['warnings'] }>('/attendance/roster/import', { fileId: stored.id, overrideReason }), r => {
    warnings.value = [...r.errors, ...r.warnings.map(w => `${w.employeeName}, ${fmtDate(w.date)}: ${ruleText(w)}`)]
    notify.success('attendance.board.importDone', { count: r.changed })
  })
}

// ---- Standing shift ----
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
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.roster')">
      <template v-if="canPlan">
        <Button :label="$t('attendance.assignShift')" icon="pi pi-user-plus" outlined @click="open" />
        <Button :label="$t('attendance.board.copy')" icon="pi pi-copy" outlined @click="openCopy" />
        <Button :aria-label="$t('common.export')" :title="$t('common.export')" icon="pi pi-download" outlined @click="exportFile" />
        <Button :aria-label="$t('common.import')" :title="$t('attendance.board.importHint')" icon="pi pi-upload" outlined @click="fileInput?.click()" />
        <input ref="fileInput" type="file" accept=".xlsx,.csv" class="hidden" @change="importFile" />
        <Button :label="$t('attendance.board.publish')" icon="pi pi-send" :disabled="!board?.draftDays" @click="publish" />
      </template>
    </PageHeader>

    <div class="mb-3 flex flex-wrap items-center gap-2">
      <InputText v-model="search" :placeholder="$t('common.search')" class="w-44" @keyup.enter="refilter" @change="refilter" />
      <FieldInput v-model="departmentId" :field="deptField" class="!w-52" @update:model-value="refilter" />
      <Select v-model="span" :options="spans" option-label="label" option-value="value" class="w-32" :aria-label="$t('attendance.board.adjustPeriod')" @update:model-value="load" />
      <div class="flex items-center">
        <Button icon="pi pi-chevron-left" text rounded class="rtl:rotate-180" :aria-label="$t('common.previous')" @click="move(-1)" />
        <span class="text-sm font-medium">{{ fmtDate(dates[0]) }} – {{ fmtDate(dates[span - 1]) }}</span>
        <Button icon="pi pi-chevron-right" text rounded class="rtl:rotate-180" :aria-label="$t('common.next')" @click="move(1)" />
      </div>
      <span v-if="board?.draftDays" class="ms-auto flex items-center gap-2 text-sm text-amber-600"><i class="pi pi-pencil" />{{ $t('attendance.board.drafts', { count: board.draftDays }) }}
        <Button :label="$t('attendance.board.discard')" text size="small" severity="secondary" @click="discard" /></span>
    </div>

    <Message v-if="warnings.length" severity="warn" class="mb-3" closable @close="warnings = []">
      <ul class="space-y-0.5 text-sm"><li v-for="(w, i) in warnings.slice(0, 8)" :key="i">{{ w }}</li><li v-if="warnings.length > 8">+{{ warnings.length - 8 }}</li></ul>
    </Message>

    <div v-if="canPlan" class="hcm-card sticky top-0 z-20 mb-3 flex min-h-14 flex-wrap items-center gap-2 !p-3" data-test="roster-toolbar">
      <span v-if="!selected.size" class="text-sm text-surface-500">{{ $t('attendance.board.tip') }}</span>
      <template v-else>
        <span class="text-sm font-medium">{{ $t('attendance.board.selected', { count: selected.size }) }}</span>
        <button v-for="s in activeShifts" :key="s.id" type="button" class="rounded px-2 py-1 text-xs font-medium text-white" :style="{ background: s.color }" :title="`${s.name} ${hhmm(s.startTime)}–${hhmm(s.endTime)}`" @click="setDays('Work', s.id)">{{ s.code }}</button>
        <Button :label="$t('attendance.board.off')" size="small" severity="secondary" @click="setDays('Off')" />
        <Button :label="$t('attendance.board.cleared')" size="small" severity="secondary" text @click="setDays(null)" />
        <label class="flex items-center gap-1 text-xs"><input v-model="onCall" type="checkbox" />{{ $t('attendance.board.onCall') }}</label>
        <Select v-if="posts.length" v-model="postId" :options="posts.filter(p => p.isActive)" option-label="name" option-value="id" show-clear :placeholder="$t('fields.postId')" class="w-44" size="small" />
        <Button :label="$t('attendance.board.applyRotation')" icon="pi pi-sync" size="small" outlined @click="openPattern" />
        <Button :label="$t('attendance.board.clear')" size="small" text severity="secondary" class="ms-auto" @click="selected = new Set()" />
      </template>
    </div>

    <div class="hcm-card overflow-x-auto !p-0">
      <table class="w-full border-collapse text-xs">
        <thead><tr>
          <th class="sticky start-0 z-10 min-w-48 bg-surface-0 p-2 text-start dark:bg-surface-900">{{ $t('fields.employee') }}</th>
          <th v-for="d in dates" :key="d.getTime()" class="min-w-14 p-1 text-center font-normal"><div class="text-surface-500">{{ fmtDate(d, { weekday: 'short' }) }}</div><div class="font-semibold">{{ d.getDate() }}</div></th>
        </tr></thead>
        <tbody>
          <tr v-if="board && !board.rows.length"><td :colspan="span + 1" class="p-8 text-center text-surface-500">{{ $t('attendance.board.empty') }}</td></tr>
          <tr v-for="r in board?.rows ?? []" :key="r.employeeId" class="border-t border-surface-100 dark:border-surface-800">
            <td class="sticky start-0 z-10 bg-surface-0 p-2 dark:bg-surface-900">
              <button type="button" class="flex items-center gap-2 text-start" @click="toggleRow(r)">
                <span class="flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-primary-100 text-[10px] font-semibold text-primary-700">{{ initials(r.employeeName) }}</span>
                <span><span class="block font-medium">{{ r.employeeName }}</span><span class="block text-[10px] text-surface-500">{{ r.jobTitle }}</span></span>
              </button>
            </td>
            <td v-for="(c, i) in r.days" :key="c.date" class="p-0.5">
              <button v-if="c.employed" type="button" class="relative block w-full rounded border-2 px-1 py-1.5 text-center text-[10px] font-medium"
                :class="[selected.has(keyOf(r.employeeId, c.date)) ? 'border-primary-600' : 'border-transparent', c.type === 'Off' ? 'bg-surface-100 text-surface-600 dark:bg-surface-800 dark:text-surface-300' : 'text-white', c.isLocked || c.leaveName ? 'opacity-50' : '', c.isDraft ? 'outline outline-1 outline-dashed outline-amber-500' : '', c.origin !== 'Roster' && c.type !== 'Off' ? 'opacity-70' : '']"
                :style="c.type === 'Off' ? {} : { background: shiftById.get(c.shiftId ?? '')?.color ?? '#64748b' }" :title="cellTitle(c)" :aria-label="`${r.employeeName}, ${fmtDate(c.date)}: ${cellTitle(c)}`" :aria-pressed="selected.has(keyOf(r.employeeId, c.date))" @click="toggle(r, i, $event)">
                <template v-if="c.leaveName"><i class="pi pi-sun !text-[10px]" /></template><template v-else-if="c.type === 'OnCall'"><i class="pi pi-phone !text-[9px]" /> {{ cellText(c) }}</template><template v-else>{{ cellText(c) }}</template>
                <i v-if="c.breaches.length" class="pi pi-exclamation-triangle absolute -end-0.5 -top-0.5 rounded-full bg-white !text-[10px] text-red-600" />
                <i v-else-if="c.isLocked" class="pi pi-lock absolute end-0 top-0 !text-[8px]" />
                <span v-if="c.isHoliday" class="absolute bottom-0 start-1/2 h-1 w-1 rounded-full bg-red-500" />
              </button>
            </td>
          </tr>
        </tbody>
        <tfoot v-if="board?.staffing.length">
          <tr v-for="s in board.staffing" :key="s.ruleId" class="border-t border-surface-200 dark:border-surface-700">
            <td class="sticky start-0 z-10 bg-surface-0 p-2 font-medium dark:bg-surface-900"><i class="pi pi-users me-1 !text-[10px]" />{{ s.name }}</td>
            <td v-for="d in s.days" :key="d.date" class="p-1 text-center"><span v-if="d.required" class="rounded px-1.5 py-0.5 font-semibold" :class="d.planned < d.required ? 'bg-red-100 text-red-700' : 'bg-green-100 text-green-700'" :title="$t('attendance.board.staffShort', { planned: d.planned, required: d.required })">{{ d.planned }}/{{ d.required }}</span></td>
          </tr>
        </tfoot>
      </table>
    </div>
    <Paginator v-if="(board?.total ?? 0) > pageSize" :rows="pageSize" :total-records="board!.total" :first="(page - 1) * pageSize" @page="e => { page = e.page + 1; load() }" />

    <div v-if="canPlan && swaps.length" class="hcm-card mt-4"><h3 class="mb-3 font-semibold">{{ $t('attendance.swap.toApprove') }}</h3><SwapList :swaps="swaps" approve @changed="loadSwaps(); load()" /></div>

    <Dialog v-model:visible="dialog" modal :header="$t('attendance.assignShift')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }">
      <label class="hcm-label">{{ $t('fields.employees') }}</label>
      <MultiSelect v-model="picked" :options="candidates" option-label="displayName" filter :filter-placeholder="$t('common.search')" display="chip" class="mb-3 w-full" @filter="searchEmployees" />
      <DynamicForm :fields="fields" :model="model" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = false" /><Button :label="$t('attendance.assign')" :disabled="!picked.length || !model.shiftId || !model.from" @click="assign" /></template>
    </Dialog>
    <Dialog v-model:visible="patternDialog" modal :header="$t('attendance.board.applyRotation')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }">
      <p class="mb-3 text-sm text-surface-500">{{ selectedEmployees.length ? selectedEmployees.map(r => r.employeeName).join(', ') : $t('attendance.board.rotationHint') }}</p>
      <DynamicForm :fields="patternFields" :model="pattern" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="patternDialog = false" /><Button :label="$t('attendance.assign')" :disabled="!pattern.patternId || !pattern.from || !pattern.to || !selectedEmployees.length" @click="applyPattern" /></template>
    </Dialog>
    <Dialog v-model:visible="copyDialog" modal :header="$t('attendance.board.copy')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }">
      <DynamicForm :fields="copyFields" :model="copy" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="copyDialog = false" /><Button :label="$t('attendance.board.copy')" :disabled="!copy.sourceFrom || !copy.targetFrom" @click="applyCopy" /></template>
    </Dialog>
    <Dialog :visible="!!override" modal :header="$t('attendance.board.override')" :style="{ width: '32rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="override = null">
      <template v-if="override">
        <p class="mb-2 font-medium">{{ override.message }}</p><p class="mb-3 text-sm text-surface-500">{{ $t('attendance.board.overrideHint') }}</p>
        <label class="hcm-label" for="override-reason">{{ $t('attendance.board.overrideReason') }}</label><InputText id="override-reason" v-model="override.reason" class="w-full" maxlength="500" />
      </template>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="override = null" /><Button :label="$t('attendance.board.continue')" severity="danger" :disabled="!override?.reason.trim()" @click="override?.retry(override.reason)" /></template>
    </Dialog>
  </div>
</template>
