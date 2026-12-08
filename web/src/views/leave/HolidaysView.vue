<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import InputNumber from 'primevue/inputnumber'
import Checkbox from 'primevue/checkbox'
import DatePicker from 'primevue/datepicker'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import LocalizedInput from '@/components/LocalizedInput.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import type { LocalizedText } from '@/api/types'
import { fmtDate, isoDate, loc, parseDate } from '@/utils/format'
import { invalidateOptions } from '@/resources/options'
import { useNotify } from '@/composables/useNotify'

interface Holiday { id?: string; date: string; name: LocalizedText; isOptional: boolean; isHalfDay: boolean }
interface Calendar { id: string; name: string; countryCode: string; isDefaultForCountry: boolean; holidays: Holiday[] }
const notify = useNotify()
const year = ref(new Date().getFullYear())
const years = Array.from({ length: 5 }, (_, i) => new Date().getFullYear() + 2 - i)
const calendars = ref<Calendar[]>([])
const selectedId = ref<string | null>(null)
const selected = computed(() => calendars.value.find(c => c.id === selectedId.value) ?? null)
const holidays = ref<Holiday[]>([])
const dirty = ref(false)
async function load() {
  calendars.value = (await notify.attempt(() => http.get<Calendar[]>('/leave/holiday-calendars', { year: year.value }))) ?? []
  if (!selected.value) selectedId.value = calendars.value[0]?.id ?? null
  pick()
}
function pick() { holidays.value = (selected.value?.holidays ?? []).map(h => ({ ...h })).sort((a, b) => a.date.localeCompare(b.date)); dirty.value = false }
onMounted(load)

const editing = ref<{ index: number; h: Holiday & { d: Date | null } } | null>(null)
function edit(index = -1) {
  const h = index >= 0 ? holidays.value[index] : { date: `${year.value}-01-01`, name: { en: '' }, isOptional: false, isHalfDay: false }
  editing.value = { index, h: { ...h, d: parseDate(h.date) } }
}
function commit() {
  const e = editing.value!
  const h: Holiday = { id: e.h.id, date: isoDate(e.h.d)!, name: e.h.name, isOptional: e.h.isOptional, isHalfDay: e.h.isHalfDay }
  if (e.index >= 0) holidays.value[e.index] = h; else holidays.value.push(h)
  holidays.value.sort((a, b) => a.date.localeCompare(b.date)); dirty.value = true; editing.value = null
}
function removeAt(i: number) { holidays.value.splice(i, 1); dirty.value = true }
const body = (c: Calendar, extra: Model = {}) => ({ id: c.id, name: c.name, countryCode: c.countryCode, isDefaultForCountry: c.isDefaultForCountry, holidays: null, copyFromYear: null, copyToYear: null, ...extra })
async function save() {
  const c = selected.value!
  const ok = await notify.attempt(() => http.post('/leave/holiday-calendars', body(c, { holidays: holidays.value.map(({ date, name, isOptional, isHalfDay }) => ({ date, name, isOptional, isHalfDay })) })), 'common.saved')
  if (ok !== undefined) { invalidateOptions('holidayCalendars'); load() }
}
const copyTo = ref<number | null>(null)
async function copyYear() {
  const ok = await notify.attempt(() => http.post('/leave/holiday-calendars', body(selected.value!, { copyFromYear: year.value, copyToYear: copyTo.value })), 'leave.holidaysCopied')
  if (ok !== undefined) { year.value = copyTo.value ?? year.value; copyTo.value = null; load() }
}
const calDialog = ref<Model | null>(null)
const calFields: FieldDef[] = [{ key: 'name', type: 'text', required: true, span: 2 }, { key: 'countryCode', type: 'select', options: 'countries', required: true }, { key: 'isDefaultForCountry', type: 'bool' }]
async function saveCalendar() {
  const id = await notify.attempt(() => http.post<string>('/leave/holiday-calendars', { id: calDialog.value!.id ?? null, holidays: null, copyFromYear: null, copyToYear: null, ...calDialog.value }), 'common.saved')
  if (id) { calDialog.value = null; selectedId.value = id; invalidateOptions('holidayCalendars'); load() }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.holidays')">
      <Select v-model="year" :options="years" class="w-28" @update:model-value="load" />
      <Button :label="$t('leave.newCalendar')" icon="pi pi-plus" outlined @click="calDialog = { isDefaultForCountry: false }" />
    </PageHeader>
    <EmptyState v-if="!calendars.length" icon="pi pi-calendar" :title="$t('leave.noCalendars')" />
    <div v-else class="grid gap-4 lg:grid-cols-4">
      <div class="hcm-card !p-2">
        <button v-for="c in calendars" :key="c.id" type="button" class="flex w-full items-center justify-between rounded-lg p-3 text-start" :class="c.id === selectedId ? 'bg-primary-50 text-primary-700 dark:bg-primary-900/30 dark:text-primary-200' : 'hover:bg-surface-50 dark:hover:bg-surface-800'" @click="selectedId = c.id; pick()">
          <span><span class="block font-medium">{{ c.name }}</span><span class="text-xs text-surface-500">{{ c.countryCode }}<template v-if="c.isDefaultForCountry"> · {{ $t('common.default') }}</template></span></span>
          <span class="text-xs text-surface-500">{{ c.holidays.length }}</span>
        </button>
      </div>
      <div v-if="selected" class="hcm-card lg:col-span-3">
        <div class="mb-3 flex flex-wrap items-center justify-between gap-2">
          <h3 class="font-semibold">{{ selected.name }} · {{ year }}
            <Button icon="pi pi-pencil" text rounded size="small" :aria-label="$t('common.edit')" @click="calDialog = { id: selected.id, name: selected.name, countryCode: selected.countryCode, isDefaultForCountry: selected.isDefaultForCountry }" />
          </h3>
          <div class="flex flex-wrap gap-2">
            <InputNumber v-model="copyTo" :use-grouping="false" :placeholder="$t('leave.copyToYear')" class="w-36" input-class="w-full" />
            <Button :label="$t('leave.copy')" icon="pi pi-copy" outlined :disabled="!copyTo" @click="copyYear" />
            <Button :label="$t('leave.addHoliday')" icon="pi pi-plus" outlined @click="edit()" />
            <Button :label="$t('common.save')" icon="pi pi-check" :disabled="!dirty" @click="save" />
          </div>
        </div>
        <DataTable :value="holidays" size="small">
          <template #empty>{{ $t('common.nothingHere') }}</template>
          <Column :header="$t('fields.date')"><template #body="{ data }">{{ fmtDate(data.date, { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' }) }}</template></Column>
          <Column :header="$t('fields.name')"><template #body="{ data }">{{ loc(data.name) }}</template></Column>
          <Column :header="$t('fields.isOptional')"><template #body="{ data }"><i v-if="data.isOptional" class="pi pi-check" /></template></Column>
          <Column :header="$t('fields.isHalfDay')"><template #body="{ data }"><i v-if="data.isHalfDay" class="pi pi-check" /></template></Column>
          <Column body-class="text-end whitespace-nowrap"><template #body="{ index }"><Button icon="pi pi-pencil" text rounded :aria-label="$t('common.edit')" @click="edit(index)" /><Button icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="removeAt(index)" /></template></Column>
        </DataTable>
      </div>
    </div>
    <Dialog :visible="!!editing" modal :header="$t('leave.holiday')" :style="{ width: '28rem' }" @update:visible="v => !v && (editing = null)">
      <div v-if="editing" class="space-y-3">
        <div><label class="hcm-label">{{ $t('fields.date') }}</label><DatePicker v-model="editing.h.d" date-format="dd M yy" class="w-full" /></div>
        <div><label class="hcm-label">{{ $t('fields.name') }}</label><LocalizedInput v-model="editing.h.name" /></div>
        <label class="flex items-center gap-2"><Checkbox v-model="editing.h.isOptional" binary />{{ $t('fields.isOptional') }}</label>
        <label class="flex items-center gap-2"><Checkbox v-model="editing.h.isHalfDay" binary />{{ $t('fields.isHalfDay') }}</label>
      </div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="editing = null" /><Button :label="$t('common.ok')" :disabled="!editing?.h.d || !editing?.h.name?.en" @click="commit" /></template>
    </Dialog>
    <Dialog :visible="!!calDialog" modal :header="$t('leave.calendar')" :style="{ width: '30rem' }" @update:visible="v => !v && (calDialog = null)">
      <DynamicForm v-if="calDialog" :fields="calFields" :model="calDialog" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="calDialog = null" /><Button :label="$t('common.save')" :disabled="!calDialog?.name || !calDialog?.countryCode" @click="saveCalendar" /></template>
    </Dialog>
  </div>
</template>
