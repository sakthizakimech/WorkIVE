<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import DatePicker from 'primevue/datepicker'
import Textarea from 'primevue/textarea'
import Message from 'primevue/message'
import ProgressBar from 'primevue/progressbar'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import EmptyState from '@/components/EmptyState.vue'
import EmployeePicker from '@/components/EmployeePicker.vue'
import FieldInput from '@/components/FieldInput.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import { http } from '@/api/http'
import type { CursorPage, Holiday, LeaveBalance, LeavePreview, LeaveRequest, LeaveType } from '@/api/types'
import { fmtDate, fmtNumber, isoDate, loc } from '@/utils/format'
import { enumOptions } from '@/resources/options'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const route = useRoute()
const year = new Date().getFullYear()
const balances = ref<LeaveBalance[]>([])
const types = ref<LeaveType[]>([])
const requests = ref<LeaveRequest[]>([])
const cursor = ref<string | null>(null)
const hasMore = ref(false)
const holidays = ref<Holiday[]>([])
const instanceId = ref<string | null>(null)

async function load() {
  const [b, t, r, h] = await Promise.allSettled([
    http.get<LeaveBalance[]>('/leave/balances', { year }),
    http.get<LeaveType[]>('/leave/types', { forCurrentEmployee: true }),
    http.get<CursorPage<LeaveRequest>>('/me/leave', { take: 20 }),
    http.get<Holiday[]>(`/me/holidays/${year}`)
  ])
  if (b.status === 'fulfilled') balances.value = b.value
  if (t.status === 'fulfilled') types.value = t.value.filter(x => x.isActive)
  if (r.status === 'fulfilled') { requests.value = r.value.items; cursor.value = r.value.nextCursor; hasMore.value = r.value.hasMore }
  if (h.status === 'fulfilled') holidays.value = h.value
}
async function more() {
  const r = await http.get<CursorPage<LeaveRequest>>('/me/leave', { take: 20, cursor: cursor.value })
  requests.value.push(...r.items); cursor.value = r.nextCursor; hasMore.value = r.hasMore
}
onMounted(async () => { await load(); if (route.query.apply) openApply() })

const tracked = computed(() => balances.value.filter(b => b.isBalanceTracked && (b.entitlement > 0 || b.available !== 0 || b.taken > 0)))
const upcomingHolidays = computed(() => holidays.value.filter(h => h.date >= isoDate(new Date())!).slice(0, 6))

// ---- Apply ----
const dialog = ref(false)
const form = reactive({ leaveTypeId: null as string | null, range: null as Date[] | null, startSession: 'None', endSession: 'None', reason: '', attachmentFileId: null as string | null, handoverEmployeeId: null as string | null, contactDuringLeave: '' })
const preview = ref<LeavePreview | null>(null)
const submitting = ref(false)
const selectedType = computed(() => types.value.find(t => t.id === form.leaveTypeId))
const typeOptions = computed(() => types.value.map(t => ({ value: t.id, label: loc(t.name), color: t.color })))
const sessions = enumOptions('HalfDaySession')
const start = computed(() => form.range?.[0] ?? null)
const end = computed(() => form.range?.[1] ?? form.range?.[0] ?? null)
const needsAttachment = computed(() => selectedType.value?.requireAttachmentAfterDays != null && (preview.value?.days ?? 0) > selectedType.value.requireAttachmentAfterDays)

function openApply() {
  Object.assign(form, { leaveTypeId: types.value[0]?.id ?? null, range: null, startSession: 'None', endSession: 'None', reason: '', attachmentFileId: null, handoverEmployeeId: null, contactDuringLeave: '' })
  preview.value = null
  dialog.value = true
}
let timer: ReturnType<typeof setTimeout> | undefined
watch(() => [form.leaveTypeId, start.value, end.value, form.startSession, form.endSession], () => {
  clearTimeout(timer)
  preview.value = null
  if (!form.leaveTypeId || !start.value) return
  timer = setTimeout(async () => {
    try {
      preview.value = await http.get<LeavePreview>('/leave/requests/preview', { leaveTypeId: form.leaveTypeId, startDate: isoDate(start.value), endDate: isoDate(end.value), startSession: form.startSession, endSession: form.endSession })
    } catch (e) { notify.error(e) }
  }, 300)
})
async function submit() {
  submitting.value = true
  const id = await notify.attempt(() => http.post<string>('/leave/requests', {
    leaveTypeId: form.leaveTypeId, startDate: isoDate(start.value), endDate: isoDate(end.value), startSession: form.startSession, endSession: form.endSession,
    reason: form.reason || null, attachmentFileId: form.attachmentFileId, handoverEmployeeId: form.handoverEmployeeId, contactDuringLeave: form.contactDuringLeave || null
  }), 'leave.submitted')
  submitting.value = false
  if (id) { dialog.value = false; load() }
}
async function cancel(r: LeaveRequest) {
  if (!(await notify.ask('leave.confirmCancel'))) return
  const ok = await notify.attempt(() => http.post(`/leave/requests/${r.id}/cancel`, { reason: null }), 'leave.cancelled')
  if (ok !== undefined) load()
}
const canCancel = (r: LeaveRequest) => ['Submitted', 'InProgress', 'Returned', 'Draft'].includes(r.status) || (r.status === 'Approved' && r.startDate > isoDate(new Date())!)
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myLeave')" :subtitle="$t('leave.myLeaveHint')">
      <Button :label="$t('leave.apply')" icon="pi pi-calendar-plus" @click="openApply" />
    </PageHeader>

    <div class="mb-5 grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
      <div v-for="b in tracked" :key="b.leaveTypeId" class="hcm-card">
        <div class="flex items-center justify-between">
          <span class="flex items-center gap-2 text-sm font-medium"><span class="h-2.5 w-2.5 rounded-full" :style="{ background: b.color }" />{{ b.name }}</span>
          <span class="text-xs text-surface-500">{{ b.unit === 'Hour' ? $t('leave.hours') : $t('leave.days') }}</span>
        </div>
        <div class="mt-2 text-3xl font-semibold">{{ fmtNumber(b.available, 1) }}</div>
        <ProgressBar :value="b.entitlement ? Math.min(100, (b.taken / b.entitlement) * 100) : 0" :show-value="false" class="mt-2 !h-1.5" />
        <div class="mt-2 flex justify-between text-xs text-surface-500">
          <span>{{ $t('leave.taken') }}: {{ fmtNumber(b.taken, 1) }}</span><span>{{ $t('leave.pending') }}: {{ fmtNumber(b.pending, 1) }}</span><span>{{ $t('leave.entitled') }}: {{ fmtNumber(b.entitlement, 1) }}</span>
        </div>
      </div>
    </div>

    <div class="grid gap-4 xl:grid-cols-3">
      <div class="hcm-card xl:col-span-2">
        <h3 class="mb-3 font-semibold">{{ $t('leave.myRequests') }}</h3>
        <DataTable :value="requests" size="small" data-key="id">
          <template #empty><EmptyState icon="pi pi-calendar" :title="$t('leave.noRequests')" /></template>
          <Column :header="$t('fields.leaveTypeName')"><template #body="{ data }"><span class="flex items-center gap-2"><span class="h-2.5 w-2.5 rounded-full" :style="{ background: data.color }" />{{ data.leaveTypeName }}</span></template></Column>
          <Column :header="$t('fields.dates')"><template #body="{ data }">{{ fmtDate(data.startDate) }}<template v-if="data.endDate !== data.startDate"> – {{ fmtDate(data.endDate) }}</template></template></Column>
          <Column :header="$t('fields.days')"><template #body="{ data }">{{ fmtNumber(data.days, 1) }}</template></Column>
          <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="WorkflowStatus" /></template></Column>
          <Column body-class="text-end whitespace-nowrap">
            <template #body="{ data }">
              <Button v-if="data.workflowInstanceId" icon="pi pi-history" text rounded size="small" severity="secondary" :aria-label="$t('workflow.trail')" @click="instanceId = data.workflowInstanceId" />
              <Button v-if="canCancel(data)" icon="pi pi-ban" text rounded size="small" severity="danger" :aria-label="$t('common.cancel')" @click="cancel(data)" />
            </template>
          </Column>
        </DataTable>
        <Button v-if="hasMore" :label="$t('common.loadMore')" text class="mt-2" @click="more" />
      </div>
      <div class="hcm-card">
        <h3 class="mb-3 font-semibold">{{ $t('leave.upcomingHolidays') }}</h3>
        <EmptyState v-if="!upcomingHolidays.length" icon="pi pi-sun" />
        <ul class="space-y-2">
          <li v-for="h in upcomingHolidays" :key="h.id" class="flex items-center gap-3">
            <div class="flex h-11 w-11 shrink-0 flex-col items-center justify-center rounded-lg bg-primary-50 text-primary-700 dark:bg-primary-900/30 dark:text-primary-200">
              <span class="text-[10px] uppercase">{{ fmtDate(h.date, { month: 'short' }) }}</span><span class="text-sm font-semibold leading-none">{{ fmtDate(h.date, { day: 'numeric' }) }}</span>
            </div>
            <div><p class="text-sm font-medium">{{ loc(h.name) }}</p><p class="text-xs text-surface-500">{{ fmtDate(h.date, { weekday: 'long' }) }}<template v-if="h.isOptional"> · {{ $t('leave.optional') }}</template></p></div>
          </li>
        </ul>
      </div>
    </div>

    <Dialog v-model:visible="dialog" modal :header="$t('leave.apply')" :style="{ width: '36rem' }" :breakpoints="{ '640px': '96vw' }">
      <form id="apply-leave" class="space-y-4" @submit.prevent="submit">
        <div>
          <label class="mb-1 block text-sm font-medium">{{ $t('fields.leaveTypeId') }}</label>
          <Select v-model="form.leaveTypeId" :options="typeOptions" option-label="label" option-value="value" fluid>
            <template #option="{ option }"><span class="flex items-center gap-2"><span class="h-3 w-3 rounded-full" :style="{ background: option.color }" />{{ option.label }}</span></template>
          </Select>
        </div>
        <div>
          <label class="mb-1 block text-sm font-medium">{{ $t('fields.dates') }}</label>
          <DatePicker v-model="form.range" selection-mode="range" :manual-input="false" date-format="dd/mm/yy" show-icon fluid :number-of-months="1" />
        </div>
        <div v-if="selectedType?.allowHalfDay" class="grid grid-cols-2 gap-3">
          <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.startSession') }}</label><Select v-model="form.startSession" :options="sessions" option-label="label" option-value="value" fluid /></div>
          <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.endSession') }}</label><Select v-model="form.endSession" :options="sessions" option-label="label" option-value="value" fluid /></div>
        </div>
        <Message v-if="preview" :severity="preview.sufficient ? 'info' : 'warn'" :closable="false">
          {{ $t('leave.previewDays', { days: fmtNumber(preview.days, 1), available: fmtNumber(preview.available, 1) }) }}
          <ul v-if="preview.warnings.length" class="mt-1 list-disc ps-5 text-sm"><li v-for="w in preview.warnings" :key="w">{{ w }}</li></ul>
        </Message>
        <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.reason') }}</label><Textarea v-model="form.reason" rows="2" auto-resize fluid /></div>
        <div>
          <label class="mb-1 block text-sm font-medium">{{ $t('fields.attachment') }}<span v-if="needsAttachment" class="text-red-500"> *</span></label>
          <FieldInput v-model="form.attachmentFileId" :field="{ key: 'leaveAttachment', type: 'file' }" />
        </div>
        <div class="grid gap-3 sm:grid-cols-2">
          <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.handoverEmployeeId') }}</label><EmployeePicker v-model="form.handoverEmployeeId" /></div>
          <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.contactDuringLeave') }}</label><FieldInput v-model="form.contactDuringLeave" :field="{ key: 'contact' }" /></div>
        </div>
      </form>
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="dialog = false" />
        <Button type="submit" form="apply-leave" :label="$t('common.submit')" icon="pi pi-send" :loading="submitting" :disabled="!form.leaveTypeId || !start || (needsAttachment && !form.attachmentFileId)" />
      </template>
    </Dialog>
    <WorkflowDialog :instance-id="instanceId" @close="instanceId = null" @changed="load" />
  </div>
</template>
