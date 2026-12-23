<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Tag from 'primevue/tag'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import ToggleSwitch from 'primevue/toggleswitch'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import StatusTag from '@/components/StatusTag.vue'
import { http } from '@/api/http'
import type { Model } from '@/resources/types'
import { fmtDateTime } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

interface Item { id: string; code: string; name: string; category: string; datasetCode: string; visibility: string; isStandard: boolean; isMine: boolean; description: string | null }
const router = useRouter()
const notify = useNotify()
const session = useSession()
const tab = ref('catalog')
const items = ref<Item[]>([])
// Dashboard tiles open the catalog on one report: /reports?code=…
const search = ref(String(router.currentRoute.value.query.code ?? ''))
const category = ref<string | null>(null)
const subs = ref<Model[]>([])
const exports = ref<Model[]>([])
onMounted(async () => {
  items.value = (await notify.attempt(() => http.get<Item[]>('/reports'))) ?? []
  if (session.can(P.Reports.Schedule)) subs.value = await http.get<Model[]>('/reports/subscriptions').catch(() => [])
  exports.value = await http.get<Model[]>('/me/exports').catch(() => [])
})
const categories = computed(() => [...new Set(items.value.map(i => i.category))].sort())
const filtered = computed(() => items.value.filter(i => (!category.value || i.category === category.value) && (!search.value || `${i.name} ${i.code} ${i.description ?? ''}`.toLowerCase().includes(search.value.toLowerCase()))))
const grouped = computed(() => {
  const g = new Map<string, Item[]>()
  for (const i of filtered.value) g.set(i.category, [...(g.get(i.category) ?? []), i])
  return [...g.entries()].sort(([a], [b]) => a.localeCompare(b))
})
const ICONS: Record<string, string> = { Employees: 'pi-users', Leave: 'pi-calendar', Attendance: 'pi-clock', Payroll: 'pi-wallet', Assets: 'pi-box', Workflow: 'pi-sitemap', Security: 'pi-shield', Compliance: 'pi-verified', Organization: 'pi-building' }
async function toggleSub(s: Model, active: boolean) { await notify.attempt(() => http.put(`/reports/subscriptions/${s.id}`, { active, delete: false })); s.isActive = active }
async function deleteSub(s: Model) {
  if (!(await notify.ask('common.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.put(`/reports/subscriptions/${s.id}`, { active: false, delete: true }), 'common.deleted')) !== undefined) subs.value = subs.value.filter(x => x.id !== s.id)
}
const download = (id: string) => notify.attempt(() => http.download(`/files/${id}`))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.reports')" :subtitle="$t('reports.count', { count: items.length })">
      <RouterLink v-if="session.can(P.Reports.Build)" v-slot="{ navigate }" to="/reports/builder" custom><Button :label="$t('reports.newReport')" icon="pi pi-plus" @click="navigate" /></RouterLink>
    </PageHeader>
    <Tabs v-model:value="tab">
      <TabList><Tab value="catalog">{{ $t('reports.catalog') }}</Tab><Tab v-if="session.can(P.Reports.Schedule)" value="subs">{{ $t('reports.subscriptions') }}</Tab><Tab value="exports">{{ $t('reports.exports') }}</Tab></TabList>
      <TabPanels class="!px-0">
        <TabPanel value="catalog">
          <div class="mb-4 flex flex-wrap gap-2">
            <InputText v-model="search" :placeholder="$t('common.search')" class="w-72" />
            <Button :label="$t('common.all')" size="small" :outlined="!!category" rounded @click="category = null" />
            <Button v-for="c in categories" :key="c" :label="c" size="small" :outlined="category !== c" rounded @click="category = c" />
          </div>
          <EmptyState v-if="!filtered.length" icon="pi pi-chart-bar" :title="$t('common.nothingHere')" />
          <div v-for="[cat, list] in grouped" :key="cat" class="mb-6">
            <h3 class="mb-2 flex items-center gap-2 font-semibold"><i class="pi" :class="ICONS[cat] ?? 'pi-folder'" />{{ cat }} <span class="text-sm font-normal text-surface-500">({{ list.length }})</span></h3>
            <div class="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
              <button v-for="r in list" :key="r.id" type="button" class="hcm-card !p-4 text-start transition hover:-translate-y-0.5 hover:shadow-md" @click="router.push(`/reports/${r.id}`)">
                <div class="flex items-start justify-between gap-2"><span class="font-medium">{{ r.name }}</span>
                  <Tag v-if="r.isMine" :value="$t('reports.mine')" severity="info" class="!text-[10px]" /><Tag v-else-if="!r.isStandard" :value="$t(`enums.ReportVisibility.${r.visibility}`)" severity="secondary" class="!text-[10px]" /></div>
                <p v-if="r.description" class="mt-1 line-clamp-2 text-sm text-surface-500">{{ r.description }}</p>
              </button>
            </div>
          </div>
        </TabPanel>
        <TabPanel value="subs">
          <DataTable :value="subs" size="small">
            <template #empty>{{ $t('reports.noSubscriptions') }}</template>
            <Column field="reportName" :header="$t('fields.report')" />
            <Column :header="$t('reports.schedule')"><template #body="{ data }"><code dir="ltr">{{ data.cronExpression }}</code> <span class="text-xs text-surface-500">{{ data.timeZone }}</span></template></Column>
            <Column field="format" :header="$t('fields.format')" />
            <Column :header="$t('reports.recipients')"><template #body="{ data }">{{ data.recipients.join(', ') }}</template></Column>
            <Column :header="$t('reports.lastRun')"><template #body="{ data }">{{ fmtDateTime(data.lastRunAt) }}<span v-if="data.lastError" v-tooltip="data.lastError" class="ms-1 text-red-500"><i class="pi pi-exclamation-circle" /></span></template></Column>
            <Column :header="$t('common.active')"><template #body="{ data }"><ToggleSwitch :model-value="data.isActive" @update:model-value="v => toggleSub(data, v)" /></template></Column>
            <Column body-class="text-end"><template #body="{ data }"><Button icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="deleteSub(data)" /></template></Column>
          </DataTable>
        </TabPanel>
        <TabPanel value="exports">
          <DataTable :value="exports" size="small">
            <template #empty>{{ $t('common.nothingHere') }}</template>
            <Column field="reportCode" :header="$t('fields.report')" />
            <Column field="format" :header="$t('fields.format')" />
            <Column field="rowCount" :header="$t('reports.rows')" />
            <Column :header="$t('fields.createdAt')"><template #body="{ data }">{{ fmtDateTime(data.createdAt) }}</template></Column>
            <Column :header="$t('fields.status')"><template #body="{ data }"><StatusTag :value="data.status" enum-name="ExportJobStatus" /><span v-if="data.error" class="ms-1 text-xs text-red-500">{{ data.error }}</span></template></Column>
            <Column body-class="text-end"><template #body="{ data }"><Button v-if="data.resultFileId" icon="pi pi-download" text rounded :aria-label="$t('common.download')" @click="download(data.resultFileId)" /></template></Column>
          </DataTable>
        </TabPanel>
      </TabPanels>
    </Tabs>
  </div>
</template>
