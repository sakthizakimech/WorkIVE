<script setup lang="ts">
import { ref } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const device = ref<Model>({ timeZone: 'Asia/Dubai' })
const fields: FieldDef[] = [
  { key: 'serialNumber', type: 'text', required: true }, { key: 'name', type: 'text', required: true },
  { key: 'branchId', type: 'select', options: 'branches' }, { key: 'timeZone', type: 'select', options: 'timeZones', required: true }
]
async function register() {
  const ok = await notify.attempt(() => http.post('/attendance/devices', device.value), 'attendance.deviceRegistered')
  if (ok !== undefined) device.value = { timeZone: device.value.timeZone }
}
const serial = ref('')
const result = ref<{ imported: number; skipped: number; errors: string[] } | null>(null)
async function importFile(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  ;(e.target as HTMLInputElement).value = ''
  if (!file) return
  const stored = await notify.attempt(() => http.upload<{ id: string }>('/files', file, { category: 'punch-import' }))
  if (!stored) return
  result.value = (await notify.attempt(() => http.post<{ imported: number; skipped: number; errors: string[] }>('/attendance/devices/punch-files', { fileId: stored.id, deviceSerial: serial.value || null }))) ?? null
}
</script>

<template>
  <div class="grid gap-4 lg:grid-cols-2">
    <div class="hcm-card">
      <h3 class="mb-1 font-semibold">{{ $t('attendance.registerDevice') }}</h3>
      <p class="mb-3 text-sm text-surface-500">{{ $t('attendance.registerDeviceHint') }}</p>
      <DynamicForm :fields="fields" :model="device" />
      <Button class="mt-3" :label="$t('common.save')" icon="pi pi-check" :disabled="!device.serialNumber || !device.name" @click="register" />
    </div>
    <div class="hcm-card">
      <h3 class="mb-1 font-semibold">{{ $t('attendance.importPunches') }}</h3>
      <p class="mb-3 text-sm text-surface-500">{{ $t('attendance.importPunchesHint') }}</p>
      <label class="hcm-label">{{ $t('fields.serialNumber') }}</label>
      <InputText v-model="serial" class="mb-3 w-full" />
      <label class="p-button p-component cursor-pointer"><i class="pi pi-upload me-2" />{{ $t('common.chooseFile') }}<input type="file" accept=".csv,.txt,.dat" class="hidden" @change="importFile" /></label>
      <Message v-if="result" :severity="result.errors.length ? 'warn' : 'success'" :closable="false" class="mt-3">
        {{ $t('attendance.importResult', { imported: result.imported, skipped: result.skipped }) }}
        <ul v-if="result.errors.length" class="mt-1 list-disc ps-5 text-xs"><li v-for="(er, i) in result.errors.slice(0, 10)" :key="i">{{ er }}</li></ul>
      </Message>
    </div>
  </div>
</template>
