<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Select from 'primevue/select'
import ToggleSwitch from 'primevue/toggleswitch'
import { http } from '@/api/http'
import { invalidateOptions } from '@/resources/options'
import { useNotify } from '@/composables/useNotify'

interface Day { shiftId: string | null; onCall: boolean }
interface Pattern { id: string | null; code: string; name: string; days: Day[]; isActive: boolean }
interface ShiftDef { id: string; code: string; name: string; color: string; isActive: boolean }
const notify = useNotify()
const patterns = ref<Pattern[]>([])
const templates = ref<{ code: string; cycleDays: number; isInstalled: boolean }[]>([])
const shifts = ref<ShiftDef[]>([])
async function load() {
  const r = await notify.attempt(() => Promise.all([http.get<Pattern[]>('/attendance/roster-patterns'), http.get<typeof templates.value>('/attendance/roster-templates'), http.get<ShiftDef[]>('/attendance/shifts')]))
  if (r) [patterns.value, templates.value, shifts.value] = r
}
onMounted(load)
const shiftOf = (d: Day) => shifts.value.find(s => s.id === d.shiftId)
async function install(code: string) {
  if ((await notify.attempt(() => http.post(`/attendance/roster-templates/${code}`, { code }), 'common.saved')) !== undefined) { invalidateOptions('shifts'); load() }
}
const editing = ref<Pattern | null>(null)
const edit = (p?: Pattern) => { editing.value = p ? { ...p, days: p.days.map(d => ({ ...d })) } : { id: null, code: '', name: '', days: Array.from({ length: 7 }, () => ({ shiftId: null, onCall: false })), isActive: true } }
async function save() { if ((await notify.attempt(() => http.post('/attendance/roster-patterns', editing.value), 'common.saved')) !== undefined) { editing.value = null; load() } }
</script>

<template>
  <div class="space-y-4">
    <div class="hcm-card">
      <h3 class="font-semibold">{{ $t('attendance.board.templates') }}</h3><p class="mb-3 text-sm text-surface-500">{{ $t('attendance.board.templatesHint') }}</p>
      <div class="grid gap-3 md:grid-cols-2">
        <div v-for="x in templates" :key="x.code" class="flex items-center justify-between gap-3 rounded-lg border border-surface-200 p-3 dark:border-surface-700">
          <div><p class="text-sm font-medium">{{ $t(`attendance.board.template.${x.code}`) }}</p><p class="text-xs text-surface-500">{{ $t('attendance.board.cycleDays', { count: x.cycleDays }) }}</p></div>
          <Button :label="x.isInstalled ? $t('attendance.board.installed') : $t('attendance.board.install')" :icon="x.isInstalled ? 'pi pi-check' : 'pi pi-plus'" size="small" :disabled="x.isInstalled" @click="install(x.code)" />
        </div>
      </div>
    </div>
    <div class="hcm-card">
      <div class="mb-3 flex items-center justify-between"><h3 class="font-semibold">{{ $t('attendance.board.rotations') }}</h3><Button :label="$t('attendance.board.newRotation')" icon="pi pi-plus" size="small" @click="edit()" /></div>
      <p v-if="!patterns.length" class="py-4 text-center text-sm text-surface-500">{{ $t('common.nothingHere') }}</p>
      <div v-for="p in patterns" :key="p.id ?? p.code" class="flex flex-wrap items-center gap-3 border-t border-surface-100 py-3 dark:border-surface-800" :class="p.isActive ? '' : 'opacity-50'">
        <div class="w-60"><p class="text-sm font-medium">{{ p.name }}</p><p class="text-xs text-surface-500">{{ p.code }} · {{ $t('attendance.board.cycleDays', { count: p.days.length }) }}</p></div>
        <div class="flex flex-1 flex-wrap gap-0.5"><span v-for="(d, i) in p.days" :key="i" class="h-6 min-w-6 rounded px-1 text-center text-[10px] leading-6" :class="d.shiftId ? 'text-white' : 'bg-surface-100 text-surface-500 dark:bg-surface-800'" :style="d.shiftId ? { background: shiftOf(d)?.color } : {}" :title="shiftOf(d)?.name ?? $t('attendance.board.off')">{{ i + 1 }}</span></div>
        <Button icon="pi pi-pencil" text rounded :aria-label="$t('common.edit')" @click="edit(p)" />
      </div>
    </div>
    <Dialog :visible="!!editing" modal :header="editing?.id ? editing.name : $t('attendance.board.newRotation')" :style="{ width: '44rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="editing = null">
      <div v-if="editing">
        <div class="mb-3 grid gap-3 sm:grid-cols-2">
          <div><label class="hcm-label" for="pattern-code">{{ $t('fields.code') }}</label><InputText id="pattern-code" v-model="editing.code" :disabled="!!editing.id" maxlength="20" class="w-full" /></div>
          <div><label class="hcm-label" for="pattern-name">{{ $t('fields.name') }}</label><InputText id="pattern-name" v-model="editing.name" class="w-full" /></div>
        </div>
        <label class="hcm-label">{{ $t('attendance.board.cycle') }}</label>
        <div class="grid grid-cols-2 gap-2 sm:grid-cols-4">
          <div v-for="(d, i) in editing.days" :key="i" class="rounded border border-surface-200 p-2 dark:border-surface-700">
            <div class="mb-1 flex items-center justify-between text-xs text-surface-500">{{ $t('attendance.board.dayOf', { day: i + 1 }) }}<button v-if="editing.days.length > 1" type="button" :aria-label="$t('common.delete')" @click="editing.days.splice(i, 1)"><i class="pi pi-times !text-[10px]" /></button></div>
            <Select v-model="d.shiftId" :options="shifts.filter(s => s.isActive || s.id === d.shiftId)" option-label="code" option-value="id" show-clear :placeholder="$t('attendance.board.off')" size="small" class="w-full" @update:model-value="v => { if (!v) d.onCall = false }" />
            <label v-if="d.shiftId" class="mt-1 flex items-center gap-1 text-xs"><input v-model="d.onCall" type="checkbox" />{{ $t('attendance.board.onCall') }}</label>
          </div>
        </div>
        <Button :label="$t('attendance.board.addDay')" icon="pi pi-plus" text size="small" class="mt-2" @click="editing.days.push({ shiftId: null, onCall: false })" />
        <label class="mt-2 flex items-center gap-2 text-sm"><ToggleSwitch v-model="editing.isActive" />{{ $t('fields.isActive') }}</label>
      </div>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="editing = null" /><Button :label="$t('common.save')" :disabled="!editing?.code || !editing?.name || !editing?.days.some(d => d.shiftId)" @click="save" /></template>
    </Dialog>
  </div>
</template>
