<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Message from 'primevue/message'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import DatePicker from 'primevue/datepicker'
import Tag from 'primevue/tag'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { AttendanceDay, TodayStatus } from '@/api/types'
import { fmtDate, fmtMinutes, fmtTime, isoDate } from '@/utils/format'
import { offlinePunches } from '@/utils/offlinePunches'
import { useNotify } from '@/composables/useNotify'
import type { Model } from '@/resources/types'

const notify = useNotify()
const today = ref<TodayStatus | null>(null)
const days = ref<AttendanceDay[]>([])
const summary = ref<Model | null>(null)
const month = ref(new Date())
const now = ref(new Date())
const punching = ref(false)
const queued = ref(offlinePunches.all().length)
const selfieInput = ref<HTMLInputElement | null>(null)
let clock: ReturnType<typeof setInterval> | undefined

const range = computed(() => {
  const d = month.value
  return { from: isoDate(new Date(d.getFullYear(), d.getMonth(), 1))!, to: isoDate(new Date(d.getFullYear(), d.getMonth() + 1, 0))! }
})
async function load() {
  const [t, a, s] = await Promise.allSettled([
    http.get<TodayStatus>('/me/attendance/today'),
    http.get<AttendanceDay[]>('/me/attendance', range.value),
    http.get<Model>('/attendance/summary', range.value)
  ])
  if (t.status === 'fulfilled') today.value = t.value
  if (a.status === 'fulfilled') days.value = [...a.value].sort((x, y) => y.workDate.localeCompare(x.workDate))
  if (s.status === 'fulfilled') summary.value = s.value
}
onMounted(async () => {
  clock = setInterval(() => (now.value = new Date()), 1000)
  if (queued.value) { await offlinePunches.sync().catch(() => 0); queued.value = offlinePunches.all().length }
  load()
})
onBeforeUnmount(() => clearInterval(clock))

const nextType = computed<'In' | 'Out'>(() => (today.value?.isCheckedIn ? 'Out' : 'In'))
const workedToday = computed(() => {
  const t = today.value
  if (!t) return 0
  if (t.isCheckedIn && t.punches.length) {
    const lastIn = [...t.punches].reverse().find(p => p.type === 'In')
    if (lastIn) return t.workedMinutes + Math.max(0, Math.floor((now.value.getTime() - new Date(lastIn.timestampUtc).getTime()) / 60000))
  }
  return t.workedMinutes
})

function position(): Promise<GeolocationPosition | null> {
  return new Promise(resolve => {
    if (!('geolocation' in navigator)) return resolve(null)
    navigator.geolocation.getCurrentPosition(resolve, () => resolve(null), { enableHighAccuracy: true, timeout: 10_000, maximumAge: 30_000 })
  })
}

async function punch(selfieFileId: string | null = null) {
  if (today.value?.requireSelfie && !selfieFileId && navigator.onLine) { selfieInput.value?.click(); return }
  punching.value = true
  try {
    const pos = await position()
    if (today.value?.enforceGeofence && !pos) { notify.error(new Error('attendance.locationRequired')); return }
    const body = {
      type: nextType.value, source: /Mobi|Android/i.test(navigator.userAgent) ? 'Mobile' : 'Web',
      latitude: pos?.coords.latitude ?? null, longitude: pos?.coords.longitude ?? null, selfieFileId,
      deviceId: null, clientId: crypto.randomUUID(), clientTimestampUtc: new Date().toISOString(), notes: null
    }
    if (!navigator.onLine) {
      offlinePunches.add({ type: body.type, source: body.source as 'Web' | 'Mobile', latitude: body.latitude, longitude: body.longitude, clientId: body.clientId, clientTimestampUtc: body.clientTimestampUtc, notes: null })
      queued.value = offlinePunches.all().length
      if (today.value) today.value.isCheckedIn = body.type === 'In'
      notify.info('attendance.queuedOffline')
      return
    }
    const r = await notify.attempt(() => http.post<AttendanceDay>('/me/attendance/punch', body), body.type === 'In' ? 'attendance.checkedIn' : 'attendance.checkedOut')
    if (r) await load()
  } finally { punching.value = false }
}
async function onSelfie(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  if (!file) return
  const stored = await notify.attempt(() => http.upload<{ id: string }>('/files', file, { category: 'selfie' }))
  ;(e.target as HTMLInputElement).value = ''
  if (stored) await punch(stored.id)
}

// ---- Regularization ----
const regDialog = ref(false)
const reg = ref<Model>({})
const regFields = [
  { key: 'workDate', type: 'date' as const, required: true }, { key: 'checkIn', type: 'time' as const }, { key: 'checkOut', type: 'time' as const },
  { key: 'reason', type: 'textarea' as const, required: true }
]
function openReg(d?: AttendanceDay) { reg.value = { workDate: d?.workDate ?? isoDate(new Date()), checkIn: null, checkOut: null, reason: '' }; regDialog.value = true }
async function submitReg() {
  const ok = await notify.attempt(() => http.post('/me/attendance/regularizations', reg.value), 'attendance.regularizationSubmitted')
  if (ok !== undefined) { regDialog.value = false; load() }
}
const kpis = computed(() => summary.value ? [
  ['attendance.present', summary.value.present], ['attendance.late', summary.value.late], ['attendance.absent', summary.value.absent],
  ['attendance.onLeave', summary.value.onLeave], ['attendance.worked', fmtMinutes(summary.value.totalWorkedMinutes)], ['attendance.overtime', fmtMinutes(summary.value.totalOvertimeMinutes)]
] : [])
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myAttendance')">
      <RouterLink v-slot="{ navigate }" to="/attendance/timesheets" custom><Button :label="$t('nav.timesheets')" icon="pi pi-table" outlined @click="navigate" /></RouterLink>
      <Button :label="$t('attendance.regularize')" icon="pi pi-pencil" outlined @click="openReg()" />
    </PageHeader>
    <Message v-if="queued" severity="warn" :closable="false" class="mb-4">{{ $t('attendance.pendingSync', { count: queued }) }}</Message>

    <div class="grid gap-4 lg:grid-cols-3">
      <div class="hcm-card flex flex-col items-center justify-center gap-3 text-center">
        <p class="text-sm text-surface-500">{{ fmtDate(now, { weekday: 'long', day: 'numeric', month: 'long' }) }}</p>
        <p class="font-mono text-4xl font-semibold tabular-nums" dir="ltr">{{ fmtDate(now, { hour: '2-digit', minute: '2-digit', second: '2-digit' }) }}</p>
        <p v-if="today?.shiftName" class="text-sm text-surface-500">{{ today.shiftName }}<template v-if="today.shiftStart"> · {{ today.shiftStart.slice(0, 5) }}–{{ today.shiftEnd?.slice(0, 5) }}</template></p>
        <button type="button" :disabled="punching || (today !== null && !today.webEnabled && !today.mobileEnabled)"
          class="mt-2 flex h-36 w-36 flex-col items-center justify-center rounded-full text-white shadow-lg transition active:scale-95 disabled:opacity-60"
          :class="nextType === 'In' ? 'bg-green-600 hover:bg-green-700' : 'bg-rose-600 hover:bg-rose-700'" @click="punch()">
          <i class="pi text-3xl" :class="punching ? 'pi-spin pi-spinner' : nextType === 'In' ? 'pi-sign-in' : 'pi-sign-out'" />
          <span class="mt-2 font-semibold">{{ nextType === 'In' ? $t('attendance.checkIn') : $t('attendance.checkOut') }}</span>
        </button>
        <input ref="selfieInput" type="file" accept="image/*" capture="user" class="hidden" @change="onSelfie" />
        <div class="flex gap-6 text-sm">
          <div><p class="text-surface-500">{{ $t('attendance.firstIn') }}</p><p class="font-medium">{{ fmtTime(today?.firstInUtc) || '—' }}</p></div>
          <div><p class="text-surface-500">{{ $t('attendance.worked') }}</p><p class="font-medium">{{ fmtMinutes(workedToday) }}</p></div>
          <div><p class="text-surface-500">{{ $t('attendance.lastOut') }}</p><p class="font-medium">{{ fmtTime(today?.lastOutUtc) || '—' }}</p></div>
        </div>
        <p v-if="today?.enforceGeofence" class="text-xs text-surface-500"><i class="pi pi-map-marker" /> {{ $t('attendance.geofenceNote') }}</p>
      </div>

      <div class="hcm-card lg:col-span-2">
        <div class="mb-3 flex flex-wrap items-center justify-between gap-2">
          <h3 class="font-semibold">{{ $t('attendance.history') }}</h3>
          <DatePicker v-model="month" view="month" date-format="MM yy" :manual-input="false" class="w-44" @update:model-value="load" />
        </div>
        <div class="mb-3 grid grid-cols-3 gap-2 sm:grid-cols-6">
          <div v-for="[k, v] in kpis" :key="k" class="rounded-lg bg-surface-50 p-2 text-center dark:bg-surface-800">
            <p class="text-lg font-semibold">{{ v }}</p><p class="text-xs text-surface-500">{{ $t(k as string) }}</p>
          </div>
        </div>
        <DataTable :value="days" size="small" scrollable scroll-height="26rem">
          <template #empty>{{ $t('common.nothingHere') }}</template>
          <Column :header="$t('fields.workDate')"><template #body="{ data }">{{ fmtDate(data.workDate, { weekday: 'short', day: '2-digit', month: 'short' }) }}</template></Column>
          <Column :header="$t('attendance.firstIn')"><template #body="{ data }">{{ fmtTime(data.firstInUtc) }}</template></Column>
          <Column :header="$t('attendance.lastOut')"><template #body="{ data }">{{ fmtTime(data.lastOutUtc) }}</template></Column>
          <Column :header="$t('attendance.worked')"><template #body="{ data }">{{ fmtMinutes(data.workedMinutes) }}</template></Column>
          <Column :header="$t('fields.status')">
            <template #body="{ data }">
              <span class="flex items-center gap-1"><StatusTag :value="data.status" enum-name="AttendanceStatus" />
                <Tag v-if="data.lateMinutes" :value="`+${data.lateMinutes}m`" severity="warn" class="!text-[10px]" />
                <i v-if="data.hasGeofenceViolation" v-tooltip="$t('attendance.outsideGeofence')" class="pi pi-map-marker text-red-500" />
                <i v-if="data.isRegularized" v-tooltip="$t('attendance.regularized')" class="pi pi-pencil text-surface-400" /></span>
            </template>
          </Column>
          <Column body-class="text-end"><template #body="{ data }"><Button v-if="!data.isLocked && ['Absent', 'Late', 'HalfDay', 'Pending'].includes(data.status)" :label="$t('attendance.regularize')" text size="small" @click="openReg(data)" /></template></Column>
        </DataTable>
      </div>
    </div>

    <Dialog v-model:visible="regDialog" modal :header="$t('attendance.regularize')" :style="{ width: '30rem' }" :breakpoints="{ '640px': '96vw' }">
      <DynamicForm :fields="regFields" :model="reg" />
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="regDialog = false" />
        <Button :label="$t('common.submit')" :disabled="!reg.workDate || !reg.reason" @click="submitReg" />
      </template>
    </Dialog>
  </div>
</template>
