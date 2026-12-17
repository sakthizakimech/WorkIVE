<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import InputText from 'primevue/inputtext'
import PageHeader from '@/components/PageHeader.vue'
import ResourcePage from '@/components/ResourcePage.vue'
import { resources } from '@/resources/registry'
import OrgBranch from '@/components/OrgBranch.vue'
import { http } from '@/api/http'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

interface Node { employeeId: string; name: string; jobTitle: string; photoUrl: string | null; managerId: string | null; departmentName: string | null; directReports: number }
const route = useRoute()
const router = useRouter()
const session = useSession()
const tabs = computed(() => [
  ['chart', 'organization.chart'], ['legalEntities', 'organization.legalEntities'], ['branches', 'organization.branches'], ['departments', 'organization.departments'],
  ['teams', 'organization.teams'], ['costCenters', 'organization.costCenters'], ['grades', 'organization.grades'], ['positions', 'organization.positions'],
  ['dimensions', 'organization.dimensions'], ['dimensionValues', 'organization.dimensionValues'], ['regions', 'organization.regions'],
  ['countries', 'organization.countries'], ...(session.can(P.Organization.CustomFieldsManage) ? [['customFields', 'organization.customFields']] : [])
])
const active = computed({ get: () => (route.query.tab as string) ?? 'chart', set: v => router.replace({ query: { tab: v } }) })

const nodes = ref<Node[]>([])
const expanded = ref(new Set<string>())
const search = ref('')
onMounted(async () => {
  nodes.value = await http.get<Node[]>('/organization/chart').catch(() => [])
  roots.value.forEach(r => expanded.value.add(r.employeeId))
})
const byManager = computed(() => {
  const m = new Map<string | null, Node[]>()
  const ids = new Set(nodes.value.map(n => n.employeeId))
  for (const n of nodes.value) { const k = n.managerId && ids.has(n.managerId) ? n.managerId : null; m.set(k, [...(m.get(k) ?? []), n]) }
  return m
})
const roots = computed(() => byManager.value.get(null) ?? [])
const children = (id: string) => byManager.value.get(id) ?? []
const matches = computed(() => (search.value.length < 2 ? [] : nodes.value.filter(n => n.name.toLowerCase().includes(search.value.toLowerCase())).slice(0, 8)))
function reveal(n: Node) {
  const byId = new Map(nodes.value.map(x => [x.employeeId, x]))
  let cur: Node | undefined = n
  while (cur?.managerId) { expanded.value.add(cur.managerId); cur = byId.get(cur.managerId) }
  search.value = ''
  setTimeout(() => document.getElementById(`org-${n.employeeId}`)?.scrollIntoView({ behavior: 'smooth', block: 'center', inline: 'center' }), 50)
}
const toggle = (id: string) => (expanded.value.has(id) ? expanded.value.delete(id) : expanded.value.add(id))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.organization')" />
    <Tabs v-model:value="active" lazy scrollable>
      <TabList><Tab v-for="[k, l] in tabs" :key="k" :value="k">{{ $t(l) }}</Tab></TabList>
      <TabPanels class="!px-0">
        <TabPanel value="chart">
          <div class="relative mb-3 max-w-sm">
            <InputText v-model="search" :placeholder="$t('organization.findPerson')" class="w-full" />
            <div v-if="matches.length" class="absolute z-20 mt-1 w-full rounded-lg border border-surface-200 bg-surface-0 shadow-lg dark:border-surface-700 dark:bg-surface-900">
              <button v-for="m in matches" :key="m.employeeId" type="button" class="block w-full px-3 py-2 text-start text-sm hover:bg-surface-50 dark:hover:bg-surface-800" @click="reveal(m)">{{ m.name }} <span class="text-surface-500">· {{ m.jobTitle }}</span></button>
            </div>
          </div>
          <div class="hcm-card overflow-auto">
            <div class="flex min-w-max justify-center gap-8 p-4">
              <OrgBranch v-for="r in roots" :key="r.employeeId" :node="r" :children="children" :expanded="expanded" @toggle="toggle" />
            </div>
          </div>
        </TabPanel>
        <TabPanel v-for="[k] in tabs.slice(1)" :key="k" :value="k"><ResourcePage :config="resources[k]" embedded /></TabPanel>
      </TabPanels>
    </Tabs>
  </div>
</template>

