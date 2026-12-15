<script setup lang="ts">
defineProps<{ title: string; subtitle?: string; icon?: string; back?: string }>()
</script>

<template>
  <div class="mb-5 flex flex-wrap items-center justify-between gap-3">
    <div class="flex min-w-0 items-center gap-3">
      <RouterLink v-if="back" :to="back" class="flex h-9 w-9 items-center justify-center rounded-full text-surface-500 hover:bg-surface-100 dark:hover:bg-surface-800" :aria-label="$t('common.back')">
        <i class="pi pi-arrow-left rtl:rotate-180" />
      </RouterLink>
      <div v-if="icon" class="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-primary-50 text-primary-600 dark:bg-primary-900/30 dark:text-primary-300">
        <i :class="icon" class="text-lg" />
      </div>
      <div class="min-w-0">
        <h1 class="truncate text-xl font-semibold text-surface-900 dark:text-surface-0">{{ title }}</h1>
        <p v-if="subtitle" class="truncate text-sm text-surface-500">{{ subtitle }}</p>
      </div>
    </div>
    <div class="flex flex-wrap items-center gap-2"><slot /></div>
  </div>
</template>
