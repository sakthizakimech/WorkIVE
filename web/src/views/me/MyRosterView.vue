<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import DatePicker from 'primevue/datepicker'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Select from 'primevue/select'
import PageHeader from '@/components/PageHeader.vue'
import SwapList from '@/components/SwapList.vue'
import { http } from '@/api/http'
import type { ShiftSwap } from '@/api/types'
import { fmtDate, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Day { date: string; type: string; shiftName: string | null; start: string | null; end: string | null; color: string | null; postName: string | null; isHoliday: boolean; leaveName: string | null; canSwap: boolean }
interface Colleague { employeeId: string; name: string; type: string; shiftName: string | null; onLeave: boolean }
const { t } = useI18n()
const notify = useNotify()
const start = ref((() => { const d = new Date(); d.setDate(d.getDate() - ((d.getDay() + 6) % 7)); return d })())
const add = (d: Date, n: number) => { const x = new Date(d); x.setDate(x.getDate() + n); return x }
const end = computed(() => add(start.value, 27))
const roster = ref<{ days: Day[]; allowSwaps: boolean; swapNoticeHours: number }>({ days: [], allowSwaps: false, swapNoticeHours: 0 })
const swaps = ref<ShiftSwap[]>([])
async function load() {
  const r = await notify.attempt(() => http.get<typeof roster.value>('/me/roster', { from: isoDate(start.value), to: isoDate(end.value) }))
  if (r) roster.value = r
  swaps.value = await http.get<ShiftSwap[]>('/me/roster/swaps').catch(() => [])
}
onMounted(load)
function move(n: number) { start.value = add(start.value, 28 * n); load() }
const byDate = computed(() => new Map(roster.value.days.map(d => [d.date, d])))
const cells = computed(() => Array.from({ length: 28 }, (_, i) => { const date = add(start.value, i); return { date, day: byDate.value.get(isoDate(date)!) } }))
const today = isoDate(new Date())

const asking = ref<Day | null>(null)
const colleagues = ref<Colleague[]>([])
const form = ref<{ colleagueId: string | null; returnDate: Date | null; reason: string }>({ colleagueId: null, returnDate: null, reason: '' })
async function ask(d: Day) {
  form.value = { colleagueId: null, returnDate: null, reason: '' }
  asking.value = d
  colleagues.value = (await notify.attempt(() => http.get<Colleague[]>('/me/roster/colleagues', { date: d.date }))) ?? []
}
const options = computed(() => colleagues.value.map(c => ({ value: c.employeeId, disabled: c.onLeave, label: `${c.name} (${c.onLeave ? t('attendance.swap.offLeave') : c.type === 'Work' ? c.shiftName : t('attendance.swap.free')})` })))
async function submit() {
  const body = { date: asking.value!.date, colleagueId: form.value.colleagueId, returnDate: form.value.colleagueId ? isoDate(form.value.returnDate) : null, reason: form.value.reason || null }
  if ((await notify.attempt(() => http.post('/me/roster/swaps', body), 'attendance.swap.done')) !== undefined) { asking.value = null; load() }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myRoster')">
      <div class="flex items-center">
        <Button icon="pi pi-chevron-left" text rounded class="rtl:rotate-180" :aria-label="$t('common.previous')" @click="move(-1)" />
        <span class="text-sm font-medium">{{ fmtDate(start) }} – {{ fmtDate(end) }}</span>
        <Button icon="pi pi-chevron-right" text rounded class="rtl:rotate-180" :aria-label="$t('common.next')" @click="move(1)" />
      </div>
    </PageHeader>
    <div class="hcm-card">
      <div class="grid gap-2 sm:grid-cols-2 md:grid-cols-7">
        <div v-for="c in cells" :key="c.date.getTime()" class="flex min-h-24 flex-col rounded-lg border p-2 text-xs" :class="isoDate(c.date) === today ? 'border-primary-500' : 'border-surface-200 dark:border-surface-700'">
          <div class="mb-1 flex justify-between text-surface-500"><span>{{ fmtDate(c.date, { weekday: 'short', day: 'numeric', month: 'short' }) }}</span><i v-if="c.day?.isHoliday" class="pi pi-star text-amber-500" :title="$t('attendance.board.holiday')" /></div>
          <template v-if="c.day">
            <p v-if="c.day.leaveName" class="rounded bg-amber-100 px-1.5 py-1 font-medium text-amber-800">{{ c.day.leaveName }}</p>
            <p v-else-if="c.day.type === 'Off'" class="rounded bg-surface-100 px-1.5 py-1 text-surface-600 dark:bg-surface-800 dark:text-surface-300">{{ $t('attendance.board.off') }}</p>
            <template v-else>
              <p class="rounded px-1.5 py-1 font-medium text-white" :style="{ background: c.day.color ?? '#64748b' }"><i v-if="c.day.type === 'OnCall'" class="pi pi-phone !text-[10px]" /> {{ c.day.shiftName }}</p>
              <p v-if="!c.day.shiftName?.includes(c.day.start?.slice(0, 5) ?? '-')" class="mt-1 text-surface-600 dark:text-surface-300" dir="ltr">{{ c.day.start?.slice(0, 5) }}–{{ c.day.end?.slice(0, 5) }}</p>
              <p v-if="c.day.postName" class="text-surface-500"><i class="pi pi-map-marker !text-[10px]" /> {{ c.day.postName }}</p>
            </template>
            <button v-if="c.day.canSwap" type="button" class="mt-auto pt-1 text-start text-primary-600 hover:underline" @click="ask(c.day)">{{ $t('attendance.swap.ask') }}</button>
          </template>
        </div>
      </div>
    </div>
    <div v-if="roster.allowSwaps || swaps.length" class="hcm-card mt-4">
      <h3 class="font-semibold">{{ $t('attendance.swap.title') }}</h3>
      <p v-if="roster.allowSwaps" class="mb-2 text-xs text-surface-500">{{ $t('attendance.swap.notice', { hours: roster.swapNoticeHours }) }}</p>
      <p v-if="!swaps.length" class="py-3 text-sm text-surface-500">{{ $t('attendance.swap.empty') }}</p>
      <SwapList :swaps="swaps" @changed="load" />
    </div>
    <Dialog :visible="!!asking" modal :header="$t('attendance.swap.ask')" :style="{ width: '30rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="asking = null">
      <div v-if="asking" class="space-y-3">
        <p class="font-medium">{{ asking.shiftName }}, {{ fmtDate(asking.date) }}</p>
        <div><label class="hcm-label">{{ $t('attendance.swap.colleague') }}</label><Select v-model="form.colleagueId" :options="options" option-label="label" option-value="value" option-disabled="disabled" filter show-clear :placeholder="$t('attendance.swap.anyone')" class="w-full" /></div>
        <div v-if="form.colleagueId"><label class="hcm-label">{{ $t('attendance.swap.returnDate') }}</label><DatePicker v-model="form.returnDate" date-format="dd M yy" show-button-bar class="w-full" /></div>
        <div><label class="hcm-label" for="swap-reason">{{ $t('fields.reason') }}</label><InputText id="swap-reason" v-model="form.reason" maxlength="500" class="w-full" /></div>
      </div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="asking = null" /><Button :label="$t('common.submit')" @click="submit" /></template>
    </Dialog>
  </div>
</template>
