<script setup lang="ts">
import { computed } from 'vue'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Chart from 'primevue/chart'
import type { ReportResult } from '@/api/types'
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber } from '@/utils/format'

/** Renders a report result: optional chart, then the grid with a totals row. */
const props = defineProps<{ result: ReportResult; chart?: { type: string; x: string | null; y: string[] | null; series: string | null } | null; loading?: boolean }>()
const emit = defineEmits<{ page: [number, number] }>()
function cell(v: unknown, type: string) {
  if (v === null || v === undefined) return ''
  if (type === 'Money') return fmtMoney(Number(v))
  if (type === 'Number') return fmtNumber(Number(v), Number.isInteger(Number(v)) ? 0 : 2)
  if (type === 'Date') return fmtDate(String(v))
  if (type === 'DateTime') return fmtDateTime(String(v))
  if (type === 'Boolean') return v ? '✓' : ''
  return String(v)
}
const PALETTE = ['#6366f1', '#22c55e', '#f59e0b', '#ef4444', '#06b6d4', '#a855f7', '#84cc16', '#ec4899', '#14b8a6', '#f97316']
const chartData = computed(() => {
  const c = props.chart
  if (!c?.x || !c.y?.length || !props.result.rows.length) return null
  const labels = props.result.rows.map(r => String(r[c.x!] ?? ''))
  const pie = c.type === 'pie' || c.type === 'doughnut' || c.type === 'donut'
  return {
    labels,
    datasets: c.y.map((key, i) => ({
      label: props.result.columns.find(col => col.key === key)?.label ?? key,
      data: props.result.rows.map(r => Number(r[key] ?? 0)),
      backgroundColor: pie ? labels.map((_, j) => PALETTE[j % PALETTE.length]) : PALETTE[i % PALETTE.length],
      borderColor: PALETTE[i % PALETTE.length], tension: 0.3, fill: false
    }))
  }
})
const chartType = computed(() => ({ donut: 'doughnut', column: 'bar' } as Record<string, string>)[props.chart?.type ?? ''] ?? props.chart?.type ?? 'bar')
</script>

<template>
  <div>
    <div v-if="chartData" class="mb-4 h-72"><Chart :type="chartType" :data="chartData" :options="{ maintainAspectRatio: false, plugins: { legend: { position: 'bottom' } } }" class="h-full" /></div>
    <DataTable :value="result.rows" size="small" scrollable scroll-height="60vh" :loading="loading" lazy paginator :rows="100" :total-records="result.totalRows" :rows-per-page-options="[50, 100, 500]"
      striped-rows show-gridlines @page="e => emit('page', e.page + 1, e.rows)">
      <template #empty>{{ $t('reports.noRows') }}</template>
      <!-- Times are shown in the reader's time zone; only exports keep UTC. -->
      <Column v-for="c in result.columns" :key="c.key" :header="c.label.replace(/ \(UTC\)$/, '')" :body-class="['Number', 'Money'].includes(c.dataType) ? 'text-end tabular-nums' : ''">
        <template #body="{ data }"><span :class="c.masked ? 'text-surface-400' : ''">{{ cell(data[c.key], c.dataType) }}</span></template>
        <template v-if="result.totals" #footer><span class="font-semibold">{{ result.totals[c.key] !== undefined && result.totals[c.key] !== null ? cell(result.totals[c.key], c.dataType) : '' }}</span></template>
      </Column>
    </DataTable>
  </div>
</template>
