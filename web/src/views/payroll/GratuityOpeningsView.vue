<script setup lang="ts">
import { ref } from 'vue'
import Button from 'primevue/button'
import Message from 'primevue/message'
import ResourcePage from '@/components/ResourcePage.vue'
import { resources } from '@/resources/registry'
import { http } from '@/api/http'
import { exportCsv } from '@/utils/csv'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const page = ref<InstanceType<typeof ResourcePage> | null>(null)
const result = ref<{ imported: number; errors: string[] } | null>(null)
async function importFile(e: Event) {
  const input = e.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return
  result.value = (await notify.attempt(() => http.upload<{ imported: number; errors: string[] }>('/payroll/gratuity-openings/import', file))) ?? null
  page.value?.reload()
}
const columns = ['EmployeeNumber', 'AsOfDate', 'AccruedAmount', 'AlreadyPaid', 'ServiceFrom', 'Notes']
const template = () => exportCsv('gratuity-openings-template', columns.map(key => ({ key, label: key })),
  [{ EmployeeNumber: 'UAE-0001', AsOfDate: '2026-12-31', AccruedAmount: 25000, AlreadyPaid: 0, ServiceFrom: '', Notes: 'Migrated from previous system' }])
</script>

<template>
  <div>
    <ResourcePage ref="page" :config="resources.gratuityOpenings">
      <template #actions>
        <Button icon="pi pi-file" text v-tooltip="$t('employees.downloadTemplate')" @click="template" />
        <label class="p-button p-component p-button-outlined cursor-pointer"><i class="pi pi-upload me-2" />{{ $t('common.import') }}<input type="file" accept=".csv,.xlsx" class="hidden" @change="importFile" /></label>
      </template>
    </ResourcePage>
    <Message v-if="result" :severity="result.errors.length ? 'warn' : 'success'" class="mt-4" @close="result = null">
      {{ $t('payroll.importedCount', { count: result.imported }) }}
      <ul v-if="result.errors.length" class="mt-1 list-disc ps-5 text-xs"><li v-for="(er, i) in result.errors.slice(0, 10)" :key="i">{{ er }}</li></ul>
    </Message>
  </div>
</template>
