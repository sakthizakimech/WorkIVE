<script setup lang="ts">
import { computed } from 'vue'
import Tag from 'primevue/tag'
import { statusSeverity } from '@/utils/format'
import { enumLabel } from '@/resources/options'

const props = defineProps<{ value: string | null | undefined; enumName?: string }>()
const label = computed(() => (props.value ? enumLabel(props.enumName ?? 'Status', props.value) : ''))
</script>

<template>
  <Tag v-if="value" :value="label" :severity="statusSeverity(value)" class="!text-xs whitespace-nowrap" />
</template>
