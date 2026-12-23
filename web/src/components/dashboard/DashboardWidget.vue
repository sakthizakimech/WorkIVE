<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import Chart from 'primevue/chart'
import Skeleton from 'primevue/skeleton'
import Button from 'primevue/button'
import EmptyState from '../EmptyState.vue'
import { http } from '@/api/http'
import type { Widget, WidgetData } from '@/api/types'
import { fmtDate, fmtNumber, loc } from '@/utils/format'
import { useUi } from '@/stores/ui'

/** One dashboard tile: fetches its data (metric or report source) and renders by widget type. */
const props = defineProps<{ widget: Widget; globalFilters?: unknown; editing?: boolean }>()
const emit = defineEmits<{ remove: [] }>()
const router = useRouter()
const { t, te } = useI18n()
// Built-in metrics label their slices with status codes; people see the words the rest of the app uses.
const word = (l: string) => { const k = ['Status', 'Gender'].map(e => `enums.${e}.${l}`).find(k => te(k)); return k ? t(k) : l }
const ui = useUi()
const data = ref<WidgetData | null>(null)
const loading = ref(true)
const failed = ref(false)

async function load() {
  if (!props.widget.datasetCode) { loading.value = false; return }
  loading.value = true
  failed.value = false
  try {
    const d = await http.post<WidgetData>('/dashboards/widget-data', { source: props.widget.datasetCode, config: props.widget.config ?? {}, globalFilters: props.globalFilters ?? null })
    // A source without rows or a chart leaves these out.
    data.value = { ...d, labels: d.labels ?? [], series: d.series ?? [], columns: d.columns ?? [], rows: d.rows ?? [] }
  } catch { failed.value = true } finally { loading.value = false }
}
onMounted(load)
watch(() => [props.widget.datasetCode, props.globalFilters], load, { deep: true })

const palette = ['#6366f1', '#22c55e', '#f59e0b', '#ef4444', '#06b6d4', '#a855f7', '#ec4899', '#84cc16', '#64748b']
const type = computed(() => props.widget.type)
const textColor = computed(() => (ui.dark ? '#cbd5e1' : '#475569'))
const gridColor = computed(() => (ui.dark ? 'rgba(148,163,184,.15)' : 'rgba(100,116,139,.12)'))

const chartData = computed(() => {
  const d = data.value
  if (!d) return null
  const pie = type.value === 'Pie' || type.value === 'Donut'
  return {
    labels: d.labels.map(word),
    datasets: d.series.map((s, i) => ({
      label: s.name, data: s.data,
      backgroundColor: pie ? d.labels.map((_, j) => palette[j % palette.length]) : type.value === 'Line' ? palette[i % palette.length] + '22' : palette[i % palette.length],
      borderColor: pie ? (ui.dark ? '#0f172a' : '#fff') : palette[i % palette.length],
      fill: type.value === 'Line', tension: 0.35, borderWidth: type.value === 'Line' ? 2 : 1, borderRadius: type.value === 'Bar' ? 6 : 0, pointRadius: 2
    }))
  }
})
const chartOptions = computed(() => {
  const pie = type.value === 'Pie' || type.value === 'Donut'
  const rtl = ui.lang === 'ar'
  return {
    maintainAspectRatio: false, responsive: true,
    plugins: { legend: { display: pie || (data.value?.series.length ?? 0) > 1, position: pie ? 'right' : 'bottom', rtl, labels: { color: textColor.value, boxWidth: 12 } } },
    ...(pie ? { cutout: type.value === 'Donut' ? '62%' : 0 } : {
      scales: {
        x: { reverse: rtl, ticks: { color: textColor.value }, grid: { display: false } },
        y: { position: rtl ? 'right' : 'left', beginAtZero: true, ticks: { color: textColor.value, precision: 0 }, grid: { color: gridColor.value } }
      }
    })
  }
})
const chartType = computed(() => ({ Line: 'line', Bar: 'bar', Pie: 'pie', Donut: 'doughnut' } as Record<string, string>)[type.value] ?? 'bar')

const delta = computed(() => {
  const d = data.value
  if (!d || d.value == null || d.previousValue == null || d.previousValue === 0) return null
  return ((d.value - d.previousValue) / Math.abs(d.previousValue)) * 100
})
const gaugePercent = computed(() => Math.max(0, Math.min(100, Number(data.value?.value ?? 0))))

// Built-in lists carry ids, pictures and links next to what they show.
const HIDDEN = ['id', 'link', 'photo', 'color', 'imageFileId', 'body', 'pinned', 'kind', 'severity', 'type']
function shown(row: Record<string, unknown>, i: number) {
  if (colKeys.value.length) return cell(row, i)
  if (i === 1 && row.kind) return `${t(`dashboard.${row.kind}`)}, ${row.day}`
  const v = row[Object.keys(row).filter(k => !HIDDEN.includes(k))[i]]
  return v == null ? '' : typeof v === 'string' && /^\d{4}-\d{2}-\d{2}/.test(v) ? fmtDate(v) : typeof v === 'number' ? fmtNumber(v) : word(String(v))
}
const listRows = computed(() => (data.value?.rows ?? []).slice(0, 8))
const colKeys = computed(() => (data.value?.columns ?? []).map(c => c.key))
function cell(row: Record<string, unknown>, i: number) {
  const key = colKeys.value[i] ?? Object.keys(row)[i]
  const col = data.value?.columns.find(c => c.key === key)
  const v = row[key]
  if (v == null) return ''
  if (col?.dataType === 'Date' || col?.dataType === 'DateTime' || /date|At$/i.test(key)) return fmtDate(String(v))
  if (typeof v === 'number') return fmtNumber(v)
  if (typeof v === 'object') return loc(v as Record<string, string>)
  return String(v)
}

const quickActions: Record<string, { icon: string; label: string; to: string }> = {
  punch: { icon: 'pi pi-clock', label: 'quick.punch', to: '/me/attendance' },
  leave: { icon: 'pi pi-calendar-plus', label: 'quick.leave', to: '/me/leave?apply=1' },
  request: { icon: 'pi pi-send', label: 'quick.request', to: '/me/requests?new=1' },
  payslip: { icon: 'pi pi-wallet', label: 'quick.payslip', to: '/me/payslips' },
  approvals: { icon: 'pi pi-check-square', label: 'quick.approvals', to: '/approvals' },
  hire: { icon: 'pi pi-user-plus', label: 'quick.hire', to: '/employees/new' },
  report: { icon: 'pi pi-chart-bar', label: 'quick.report', to: '/reports' }
}
const actions = computed(() => ((props.widget.config?.actions as string[] | undefined) ?? Object.keys(quickActions).slice(0, 4)).map(a => quickActions[a]).filter(Boolean))
const open = () => { if (data.value?.link) router.push(data.value.link) }
</script>

<template>
  <div class="hcm-card flex h-full flex-col">
    <div class="mb-3 flex items-center justify-between gap-2">
      <h3 class="truncate text-sm font-semibold text-surface-700 dark:text-surface-200">{{ loc(widget.title) }}</h3>
      <div class="flex items-center">
        <Button v-if="data?.link && !editing" icon="pi pi-arrow-right" text rounded size="small" severity="secondary" :aria-label="t('common.open')" @click="open" />
        <Button v-if="editing" icon="pi pi-times" text rounded size="small" severity="danger" :aria-label="t('common.remove')" @click="emit('remove')" />
      </div>
    </div>

    <div class="min-h-0 flex-1">
      <div v-if="type === 'QuickActions'" class="grid grid-cols-2 gap-2 sm:grid-cols-4">
        <RouterLink v-for="a in actions" :key="a.to" :to="a.to" class="flex flex-col items-center gap-2 rounded-xl bg-primary-50 p-3 text-center text-sm font-medium text-primary-700 transition hover:bg-primary-100 dark:bg-primary-900/20 dark:text-primary-200">
          <i :class="a.icon" class="text-xl" />{{ t(a.label) }}
        </RouterLink>
      </div>
      <template v-else-if="loading">
        <Skeleton height="2.5rem" width="50%" class="mb-2" /><Skeleton height="1rem" width="80%" />
      </template>
      <EmptyState v-else-if="failed" icon="pi pi-exclamation-circle" :title="t('dashboard.widgetFailed')" />
      <template v-else-if="data">
        <div v-if="type === 'Kpi'" class="cursor-pointer" @click="open">
          <div class="text-3xl font-semibold text-surface-900 dark:text-surface-0">{{ fmtNumber(data.value) }}<span v-if="data.unit" class="ms-1 text-base font-normal text-surface-500">{{ data.unit }}</span></div>
          <div v-if="delta !== null" class="mt-1 text-sm" :class="delta >= 0 ? 'text-green-600' : 'text-red-600'">
            <i class="pi text-xs" :class="delta >= 0 ? 'pi-arrow-up' : 'pi-arrow-down'" /> {{ fmtNumber(Math.abs(delta), 1) }}% {{ t('dashboard.vsPrevious') }}
          </div>
          <div v-else-if="data.labels.length" class="mt-1 text-sm text-surface-500">{{ data.labels.map(word).join(' · ') }}</div>
        </div>
        <div v-else-if="type === 'Gauge'" class="flex flex-col items-center justify-center">
          <div class="relative h-28 w-28">
            <svg viewBox="0 0 36 36" class="h-full w-full -rotate-90"><circle cx="18" cy="18" r="15.9" fill="none" class="stroke-surface-200 dark:stroke-surface-700" stroke-width="3" />
              <circle cx="18" cy="18" r="15.9" fill="none" stroke="#6366f1" stroke-width="3" stroke-linecap="round" :stroke-dasharray="`${gaugePercent} 100`" /></svg>
            <span class="absolute inset-0 flex items-center justify-center text-xl font-semibold">{{ fmtNumber(data.value, 1) }}{{ data.unit ?? '%' }}</span>
          </div>
        </div>
        <div v-else-if="['Line', 'Bar', 'Pie', 'Donut'].includes(type)" class="h-full min-h-48">
          <EmptyState v-if="!data.series.length || !data.labels.length" icon="pi pi-chart-bar" :title="t('dashboard.noData')" />
          <Chart v-else :type="chartType" :data="chartData ?? undefined" :options="chartOptions" class="h-full min-h-48" />
        </div>
        <div v-else class="space-y-1 overflow-y-auto">
          <EmptyState v-if="!listRows.length" icon="pi pi-inbox" :title="t('dashboard.noData')" />
          <div v-for="(r, i) in listRows" :key="i" class="flex items-center justify-between gap-3 rounded-lg px-2 py-1.5 text-sm hover:bg-surface-50 dark:hover:bg-surface-800">
            <span class="truncate font-medium">{{ shown(r, 0) }}</span>
            <span class="shrink-0 text-surface-500">{{ shown(r, 1) }}</span>
          </div>
        </div>
      </template>
    </div>
  </div>
</template>
