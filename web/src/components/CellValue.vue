<script setup lang="ts">
import { computed } from 'vue'
import Tag from 'primevue/tag'
import Avatar from 'primevue/avatar'
import StatusTag from './StatusTag.vue'
import type { ColumnDef, Model } from '@/resources/types'
import { fmtDate, fmtDateTime, fmtMinutes, fmtMoney, fmtNumber, fmtTime, initials, loc } from '@/utils/format'
import { enumLabel } from '@/resources/options'

const props = defineProps<{ column: ColumnDef; row: Model }>()
const value = computed(() => props.column.key.split('.').reduce<any>((o, k) => (o == null ? o : o[k]), props.row)) // eslint-disable-line @typescript-eslint/no-explicit-any
const text = computed(() => {
  const c = props.column, v = value.value
  if (c.format) return c.format(props.row)
  if (v === null || v === undefined || v === '') return ''
  switch (c.type) {
    case 'date': return fmtDate(v)
    case 'datetime': return fmtDateTime(v)
    case 'time': return typeof v === 'string' && v.length <= 8 ? v.slice(0, 5) : fmtTime(v)
    case 'money': return fmtMoney(v, c.currencyKey ? props.row[c.currencyKey] : undefined)
    case 'number': return fmtNumber(v)
    case 'minutes': return fmtMinutes(v)
    case 'localized': return loc(v)
    case 'enum': return enumLabel(c.enumName ?? '', String(v))
    default: return Array.isArray(v) ? v.join(', ') : String(v)
  }
})
</script>

<template>
  <StatusTag v-if="column.type === 'status'" :value="value" :enum-name="column.enumName" />
  <i v-else-if="column.type === 'bool'" :class="value ? 'pi pi-check-circle text-green-500' : 'pi pi-minus text-surface-300'" />
  <span v-else-if="column.type === 'color'" class="inline-flex items-center gap-2"><span class="h-4 w-4 rounded-full border border-surface-200" :style="{ background: value }" />{{ value }}</span>
  <span v-else-if="column.type === 'tags'" class="flex flex-wrap gap-1"><Tag v-for="t in (value ?? [])" :key="t" :value="t" severity="secondary" class="!text-xs" /></span>
  <span v-else-if="column.type === 'avatar'" class="flex items-center gap-2">
    <Avatar :label="initials(text)" shape="circle" class="!h-8 !w-8 shrink-0 !bg-primary-100 !text-xs !text-primary-700" />
    <span class="truncate">{{ text }}</span>
  </span>
  <span v-else>{{ text }}</span>
</template>
