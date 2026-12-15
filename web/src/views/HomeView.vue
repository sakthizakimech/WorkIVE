<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import SelectButton from 'primevue/selectbutton'
import Button from 'primevue/button'
import Skeleton from 'primevue/skeleton'
import DashboardGrid from '@/components/dashboard/DashboardGrid.vue'
import { http } from '@/api/http'
import type { Dashboard } from '@/api/types'
import { useSession } from '@/stores/session'
import { fmtDate, loc } from '@/utils/format'
import { P } from '@/utils/permissions'

interface Summary { id: string; code: string; name: string; isPersonal: boolean }
const session = useSession()
const { t } = useI18n()
const list = ref<Summary[]>([])
const code = ref<string | null>(localStorage.getItem('hcm.dashboard'))
const dashboard = ref<Dashboard | null>(null)
const loading = ref(true)

const greeting = computed(() => {
  const h = new Date().getHours()
  return t(h < 12 ? 'home.morning' : h < 17 ? 'home.afternoon' : 'home.evening', { name: session.me?.displayName.split(' ')[0] ?? '' })
})
// Personal copies replace the shared dashboard with the same code.
const options = computed(() => {
  const byCode = new Map<string, Summary>()
  list.value.forEach(d => { if (!byCode.has(d.code) || d.isPersonal) byCode.set(d.code, d) })
  return [...byCode.values()].map(d => ({ label: d.name, value: d.code }))
})

onMounted(async () => {
  try { list.value = await http.get<Summary[]>('/dashboards') } catch { list.value = [] }
  if (!code.value || !options.value.some(o => o.value === code.value)) code.value = options.value[0]?.value ?? null
  if (!code.value) loading.value = false
})
watch(code, async c => {
  if (!c) return
  localStorage.setItem('hcm.dashboard', c)
  loading.value = true
  try { dashboard.value = await http.get<Dashboard>(`/dashboards/${c}`) } finally { loading.value = false }
}, { immediate: true })
</script>

<template>
  <div>
    <div class="mb-5 flex flex-wrap items-end justify-between gap-3">
      <div>
        <p class="text-sm text-surface-500">{{ fmtDate(new Date(), { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }) }}</p>
        <h1 class="text-2xl font-semibold text-surface-900 dark:text-surface-0">{{ greeting }}</h1>
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <SelectButton v-if="options.length > 1" v-model="code" :options="options" option-label="label" option-value="value" :allow-empty="false" size="small" />
        <RouterLink v-if="code && session.can(P.Dashboards.Customize)" v-slot="{ navigate }" :to="`/dashboards/${code}?edit=1`" custom>
          <Button icon="pi pi-sliders-h" :label="$t('dashboard.customize')" text size="small" @click="navigate" />
        </RouterLink>
      </div>
    </div>
    <div v-if="loading" class="grid gap-4 md:grid-cols-3"><Skeleton v-for="i in 6" :key="i" height="9rem" /></div>
    <template v-else-if="dashboard">
      <h2 class="sr-only">{{ loc(dashboard.name) }}</h2>
      <DashboardGrid :widgets="dashboard.widgets" :global-filters="dashboard.globalFilters" />
    </template>
  </div>
</template>
