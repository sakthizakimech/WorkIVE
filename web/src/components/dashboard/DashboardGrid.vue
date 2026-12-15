<script setup lang="ts">
import { computed } from 'vue'
import DashboardWidget from './DashboardWidget.vue'
import type { Widget } from '@/api/types'

/** 12-column layout using each widget's x/y/w/h; collapses to one column on small screens. */
const props = defineProps<{ widgets: Widget[]; globalFilters?: unknown; editing?: boolean }>()
const emit = defineEmits<{ remove: [Widget] }>()
// Literal class names so Tailwind can see them.
const SPAN: Record<number, string> = { 3: 'md:col-span-3', 4: 'md:col-span-4', 5: 'md:col-span-5', 6: 'md:col-span-6', 7: 'md:col-span-7', 8: 'md:col-span-8', 9: 'md:col-span-9', 10: 'md:col-span-10', 11: 'md:col-span-11', 12: 'md:col-span-12' }
const span = (w: number) => SPAN[Math.min(12, Math.max(3, w))]
const ordered = computed(() => [...props.widgets].sort((a, b) => a.y - b.y || a.x - b.x))
</script>

<template>
  <div class="grid grid-cols-1 gap-4 md:grid-cols-12" style="grid-auto-rows: minmax(3.25rem, auto)">
    <div v-for="w in ordered" :key="w.id" class="col-span-1" :class="span(w.w)" :style="{ gridRow: `span ${Math.max(2, w.h)}` }">
      <DashboardWidget :widget="w" :global-filters="globalFilters" :editing="editing" @remove="emit('remove', w)" />
    </div>
  </div>
</template>
