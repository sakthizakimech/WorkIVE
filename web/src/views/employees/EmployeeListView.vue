<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import SelectButton from 'primevue/selectbutton'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Avatar from 'primevue/avatar'
import Paginator from 'primevue/paginator'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import FieldInput from '@/components/FieldInput.vue'
import EmptyState from '@/components/EmptyState.vue'
import { http } from '@/api/http'
import type { EmployeeListItem, PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDate, initials } from '@/utils/format'
import { exportCsv } from '@/utils/csv'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
const router = useRouter()
const notify = useNotify()
const session = useSession()
const view = ref<'table' | 'cards'>((localStorage.getItem('hcm.employees.view') as 'table' | 'cards') ?? 'table')
const views = [{ icon: 'pi pi-list', value: 'table' }, { icon: 'pi pi-th-large', value: 'cards' }]
const rows = ref<EmployeeListItem[]>([])
const total = ref(0)
const page = ref(1)
const pageSize = ref(25)
const loading = ref(false)
const search = ref('')
const sort = ref<string | null>(null)
const filters = reactive<Model>({ legalEntityId: null, departmentId: null, branchId: null, status: null, countryCode: null, includeTerminated: false })
const filterFields: FieldDef[] = [
  { key: 'legalEntityId', type: 'select', options: 'legalEntities' }, { key: 'departmentId', type: 'select', options: 'departments' },
  { key: 'branchId', type: 'select', options: 'branches' }, { key: 'regionId', type: 'select', options: 'regions' },
  { key: 'dimensionValueId', type: 'select', options: 'dimensionValues' }, { key: 'status', type: 'select', options: 'enum:EmploymentStatus' },
  { key: 'includeTerminated', type: 'bool' }
]
const showFilters = ref(false)
async function load() {
  loading.value = true
  try {
    const r = await http.get<PagedResult<EmployeeListItem>>('/employees', { ...filters, page: page.value, pageSize: pageSize.value, search: search.value || null, sort: sort.value })
    rows.value = r.items; total.value = r.total
  } catch (e) { notify.error(e) } finally { loading.value = false }
}
onMounted(load)
let timer: ReturnType<typeof setTimeout> | undefined
function onSearch() { clearTimeout(timer); timer = setTimeout(() => { page.value = 1; load() }, 300) }
// The API sorts by name, number, hireDate or jobTitle; '-' in front for descending.
const sortKeys: Record<string, string> = { displayName: 'name', employeeNumber: 'number', hireDate: 'hireDate', jobTitle: 'jobTitle' }
function onSort(e: { sortField?: unknown; sortOrder?: number | null }) {
  const key = typeof e.sortField === 'string' ? sortKeys[e.sortField] : undefined
  sort.value = key ? `${e.sortOrder === -1 ? '-' : ''}${key}` : null
  page.value = 1; load()
}
function setView(v: 'table' | 'cards') { view.value = v; localStorage.setItem('hcm.employees.view', v) }
async function exportAll() {
  const r = await notify.attempt(() => http.get<PagedResult<EmployeeListItem>>('/employees', { ...filters, page: 1, pageSize: 200, search: search.value || null }))
  if (r) exportCsv('employees', ['employeeNumber', 'displayName', 'jobTitle', 'workEmail', 'mobilePhone', 'departmentName', 'branchName', 'legalEntityName', 'managerName', 'status', 'hireDate'].map(key => ({ key, label: t(`fields.${key}`) })), r.items as unknown as Model[])
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.employees')" :subtitle="$t('employees.count', { count: total })">
      <SelectButton :model-value="view" :options="views" option-label="value" option-value="value" :allow-empty="false" @update:model-value="setView">
        <template #option="{ option }"><i :class="option.icon" /></template>
      </SelectButton>
      <Button v-if="session.can(P.Employees.Export)" icon="pi pi-download" outlined :aria-label="$t('common.export')" @click="exportAll" />
      <RouterLink v-if="session.can(P.Employees.Import)" v-slot="{ navigate }" to="/employees/import" custom><Button icon="pi pi-upload" outlined :aria-label="$t('nav.employeeImport')" @click="navigate" /></RouterLink>
      <RouterLink v-if="session.can(P.Employees.Create)" v-slot="{ navigate }" to="/employees/new" custom><Button :label="$t('employees.hire')" icon="pi pi-user-plus" @click="navigate" /></RouterLink>
    </PageHeader>
    <div class="mb-3 flex flex-wrap gap-2">
      <span class="relative min-w-60 flex-1"><i class="pi pi-search absolute start-3 top-1/2 -translate-y-1/2 text-surface-400" /><InputText v-model="search" :placeholder="$t('employees.searchHint')" class="w-full !ps-9" @input="onSearch" /></span>
      <Button :label="$t('common.filters')" icon="pi pi-filter" :outlined="!showFilters" @click="showFilters = !showFilters" />
    </div>
    <div v-if="showFilters" class="hcm-card mb-3 grid gap-3 sm:grid-cols-3 lg:grid-cols-6">
      <div v-for="f in filterFields" :key="f.key"><label class="hcm-label">{{ $t(`fields.${f.key}`) }}</label><FieldInput v-model="filters[f.key]" :field="f" /></div>
      <div class="flex items-end"><Button :label="$t('common.apply')" class="w-full" @click="page = 1; load()" /></div>
    </div>

    <div v-if="view === 'table'" class="hcm-card">
      <DataTable :value="rows" lazy paginator :rows="pageSize" :total-records="total" :first="(page - 1) * pageSize" :rows-per-page-options="[25, 50, 100]" :loading="loading" size="small"
        row-hover class="cursor-pointer" removable-sort @page="e => { page = e.page + 1; pageSize = e.rows; load() }" @sort="onSort" @row-click="e => router.push(`/employees/${e.data.id}`)">
        <template #empty><EmptyState icon="pi pi-users" :title="$t('employees.none')" /></template>
        <Column field="displayName" :header="$t('fields.employee')" sortable>
          <template #body="{ data }">
            <span class="flex items-center gap-3">
              <Avatar :image="data.photoUrl ?? undefined" :label="data.photoUrl ? undefined : initials(data.displayName)" shape="circle" class="!bg-primary-100 !text-primary-700" />
              <span><span class="block font-medium">{{ data.displayName }}</span><span class="text-xs text-surface-500">{{ data.employeeNumber }} · {{ data.workEmail }}</span></span>
            </span>
          </template>
        </Column>
        <Column field="jobTitle" :header="$t('fields.jobTitle')" sortable />
        <Column field="departmentName" :header="$t('fields.departmentId')" />
        <Column field="legalEntityName" :header="$t('fields.legalEntityId')" />
        <Column field="managerName" :header="$t('fields.managerId')" />
        <Column field="hireDate" :header="$t('fields.hireDate')" sortable><template #body="{ data }">{{ fmtDate(data.hireDate) }}</template></Column>
        <Column field="status" :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="EmploymentStatus" /></template></Column>
      </DataTable>
    </div>
    <template v-else>
      <EmptyState v-if="!loading && !rows.length" icon="pi pi-users" :title="$t('employees.none')" />
      <div class="grid gap-3 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
        <RouterLink v-for="e in rows" :key="e.id" :to="`/employees/${e.id}`" class="hcm-card flex flex-col items-center gap-2 text-center transition hover:shadow-md">
          <Avatar :image="e.photoUrl ?? undefined" :label="e.photoUrl ? undefined : initials(e.displayName)" shape="circle" size="xlarge" class="!bg-primary-100 !text-primary-700" />
          <p class="font-semibold">{{ e.displayName }}</p><p class="text-sm text-surface-500">{{ e.jobTitle }}</p>
          <p class="text-xs text-surface-400">{{ e.departmentName }} · {{ e.branchName ?? e.legalEntityName }}</p>
          <StatusTag :value="e.status" enum-name="EmploymentStatus" />
        </RouterLink>
      </div>
      <Paginator :rows="pageSize" :total-records="total" :first="(page - 1) * pageSize" @page="e => { page = e.page + 1; load() }" />
    </template>
  </div>
</template>
