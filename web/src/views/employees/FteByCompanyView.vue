<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import DatePicker from 'primevue/datepicker'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import { fmtNumber, isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Row { legalEntityId: string; legalEntityName: string; headcount: number; homeFte: number; assignedIn: number; assignedInFte: number; totalFte: number }

const notify = useNotify()
const asOf = ref(new Date())
const rows = ref<Row[]>([])
const sum = (k: keyof Row) => rows.value.reduce((s, r) => s + (r[k] as number), 0)
const totals = computed(() => ({ headcount: sum('headcount'), homeFte: sum('homeFte'), assignedIn: sum('assignedIn'), assignedInFte: sum('assignedInFte'), totalFte: sum('totalFte') }))
async function load() {
  rows.value = (await notify.attempt(() => http.get<Row[]>('/employees/fte-by-company', { asOf: isoDate(asOf.value) }))) ?? []
}
onMounted(load)
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.fteByCompany')" :subtitle="$t('employees.fteHint')">
      <DatePicker v-model="asOf" date-format="dd M yy" show-icon class="w-48" @update:model-value="load" />
    </PageHeader>
    <div class="hcm-card">
      <DataTable :value="rows" size="small">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="legalEntityName" :header="$t('fields.legalEntityId')" sortable />
        <Column field="headcount" :header="$t('employees.headcount')" sortable />
        <Column :header="$t('employees.homeFte')" sortable field="homeFte"><template #body="{ data }">{{ fmtNumber(data.homeFte) }}</template></Column>
        <Column field="assignedIn" :header="$t('employees.assignedIn')" sortable />
        <Column :header="$t('employees.assignedInFte')" sortable field="assignedInFte"><template #body="{ data }">{{ fmtNumber(data.assignedInFte) }}</template></Column>
        <Column :header="$t('employees.totalFte')" sortable field="totalFte"><template #body="{ data }"><span class="font-semibold">{{ fmtNumber(data.totalFte) }}</span></template></Column>
      </DataTable>
      <div v-if="rows.length" class="mt-3 flex flex-wrap justify-end gap-6 text-sm font-semibold">
        <span>{{ $t('employees.headcount') }}: {{ totals.headcount }}</span>
        <span>{{ $t('employees.totalFte') }}: {{ fmtNumber(totals.totalFte) }}</span>
      </div>
    </div>
  </div>
</template>
