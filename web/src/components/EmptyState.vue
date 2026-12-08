<script setup lang="ts">
defineProps<{ icon?: string; title?: string; message?: string }>()
</script>

<template>
  <div class="flex flex-col items-center justify-center gap-2 py-10 text-center text-surface-500">
    <i :class="icon ?? 'pi pi-inbox'" class="text-4xl text-surface-300 dark:text-surface-600" />
    <p class="font-medium text-surface-700 dark:text-surface-200">{{ title ?? $t('common.nothingHere') }}</p>
    <p v-if="message" class="max-w-sm text-sm">{{ message }}</p>
    <slot />
  </div>
</template>
