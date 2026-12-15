<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Select from 'primevue/select'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import { isoDate, loc, initials, fmtDate } from '@/utils/format'
import { resolveOptions, type Option } from '@/resources/options'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

interface Entry { employeeId: string; employeeName: string; photoUrl: string | null; startDate: string; endDate: string; days: number; leaveType: string; color: string; status: string }
interface Holiday { date: string; name: Record<string, string>; isHalfDay: boolean }
const notify = useNotify()
const session = useSession()
const cursor = ref(new Date(new Date().getFullYear(), new Date().getMonth(), 1))
const departmentId = ref<string | null>(null)
const departments = ref<Option[]>([])
const entries = ref<Entry[]>([])
const holidays = ref<Holiday[]>([])
const days = computed(() => {
  const y = cursor.value.getFullYear(), m = cursor.value.getMonth(), n = new Date(y, m + 1, 0).getDate()
  return Array.from({ length: n }, (_, i) => new Date(y, m, i + 1))
})
const title = computed(() => fmtDate(cursor.value, { month: 'long', year: 'numeric' }))
async function load() {
  try {
    const r = await http.get<{ leaves: Entry[]; holidays: Holiday[] }>('/leave/calendar', { from: isoDate(days.value[0]), to: isoDate(days.value[days.value.length - 1]), departmentId: departmentId.value })
    entries.value = r.leaves; holidays.value = r.holidays
  } catch (e) { notify.error(e) }
}
onMounted(async () => { load(); if (session.can(P.Leave.RequestView)) departments.value = await resolveOptions('departments').catch(() => []) })
function shift(n: number) { cursor.value = new Date(cursor.value.getFullYear(), cursor.value.getMonth() + n, 1); load() }
const people = computed(() => {
  const map = new Map<string, { id: string; name: string; photo: string | null; items: Entry[] }>()
  for (const e of entries.value) {
    if (!map.has(e.employeeId)) map.set(e.employeeId, { id: e.employeeId, name: e.employeeName, photo: e.photoUrl, items: [] })
    map.get(e.employeeId)!.items.push(e)
  }
  return [...map.values()].sort((a, b) => a.name.localeCompare(b.name))
})
const holidayOn = (d: Date) => holidays.value.find(h => h.date === isoDate(d))
const isWeekend = (d: Date) => d.getDay() === 0 || d.getDay() === 6 || (d.getDay() === 5 && session.me?.culture?.startsWith('ar'))
function cell(p: { items: Entry[] }, d: Date) {
  const iso = isoDate(d)!
  return p.items.find(e => e.startDate <= iso && e.endDate >= iso)
}
const onLeaveToday = computed(() => { const iso = isoDate(new Date())!; return entries.value.filter(e => e.startDate <= iso && e.endDate >= iso && e.status === 'Approved').length })
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.leaveCalendar')" :subtitle="$t('leave.onLeaveToday', { count: onLeaveToday })">
      <Select v-if="departments.length" v-model="departmentId" :options="departments" option-label="label" option-value="value" show-clear filter :placeholder="$t('fields.departmentId')" class="w-52" @update:model-value="load" />
      <div class="flex items-center gap-1">
        <Button icon="pi pi-chevron-left" text rounded class="rtl:rotate-180" :aria-label="$t('common.previous')" @click="shift(-1)" />
        <span class="w-40 text-center font-medium">{{ title }}</span>
        <Button icon="pi pi-chevron-right" text rounded class="rtl:rotate-180" :aria-label="$t('common.next')" @click="shift(1)" />
      </div>
    </PageHeader>
    <div class="hcm-card overflow-x-auto !p-0">
      <table class="w-full border-collapse text-xs">
        <thead>
          <tr>
            <th class="sticky start-0 z-10 min-w-44 bg-surface-0 p-2 text-start dark:bg-surface-900">{{ $t('fields.employee') }}</th>
            <th v-for="d in days" :key="d.getDate()" class="min-w-7 p-1 text-center font-normal" :class="[isWeekend(d) ? 'bg-surface-100 dark:bg-surface-800' : '', holidayOn(d) ? 'bg-amber-50 dark:bg-amber-900/20' : '']" :title="holidayOn(d) ? loc(holidayOn(d)!.name) : undefined">
              <div class="text-surface-400">{{ fmtDate(d, { weekday: 'narrow' }) }}</div><div class="font-semibold">{{ d.getDate() }}</div>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-if="!people.length"><td :colspan="days.length + 1" class="p-8 text-center text-surface-500">{{ $t('leave.calendarEmpty') }}</td></tr>
          <tr v-for="p in people" :key="p.id" class="border-t border-surface-100 dark:border-surface-800">
            <td class="sticky start-0 z-10 bg-surface-0 p-2 dark:bg-surface-900">
              <span class="flex items-center gap-2"><span class="flex h-6 w-6 items-center justify-center rounded-full bg-primary-100 text-[10px] font-semibold text-primary-700">{{ initials(p.name) }}</span>{{ p.name }}</span>
            </td>
            <td v-for="d in days" :key="d.getDate()" class="h-8 p-0.5" :class="isWeekend(d) ? 'bg-surface-50 dark:bg-surface-800/50' : ''">
              <div v-if="cell(p, d)" v-tooltip.top="`${cell(p, d)!.leaveType} · ${$t(`enums.WorkflowStatus.${cell(p, d)!.status}`)}`" class="h-full w-full rounded" :class="cell(p, d)!.status === 'Approved' ? '' : 'opacity-50 [background-image:repeating-linear-gradient(45deg,transparent,transparent_3px,rgba(255,255,255,.5)_3px,rgba(255,255,255,.5)_6px)]'" :style="{ background: cell(p, d)!.color }" />
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <div v-if="holidays.length" class="mt-4 flex flex-wrap gap-2 text-sm">
      <span v-for="h in holidays" :key="h.date" class="rounded-full bg-amber-50 px-3 py-1 text-amber-800 dark:bg-amber-900/30 dark:text-amber-200">{{ fmtDate(h.date, { day: 'numeric', month: 'short' }) }} · {{ loc(h.name) }}</span>
    </div>
  </div>
</template>
