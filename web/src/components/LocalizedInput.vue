<script setup lang="ts">
import InputText from 'primevue/inputtext'
import Textarea from 'primevue/textarea'
import type { LocalizedText } from '@/api/types'

/** Edits a LocalizedText ({ en, ar }) with one input per language; Arabic is entered right-to-left. */
const props = defineProps<{ modelValue: LocalizedText | null | undefined; multiline?: boolean; invalid?: boolean }>()
const emit = defineEmits<{ 'update:modelValue': [LocalizedText] }>()
const set = (lang: string, v: string) => emit('update:modelValue', { ...(props.modelValue ?? {}), [lang]: v })
</script>

<template>
  <div class="grid gap-2 sm:grid-cols-2">
    <div v-for="lang in ['en', 'ar']" :key="lang" class="relative">
      <span class="pointer-events-none absolute top-2 z-10 rounded bg-surface-100 px-1.5 text-[10px] font-semibold uppercase text-surface-500 ltr:right-2 rtl:left-2 dark:bg-surface-700">{{ lang }}</span>
      <Textarea v-if="multiline" :model-value="modelValue?.[lang] ?? ''" :dir="lang === 'ar' ? 'rtl' : 'ltr'" :invalid="invalid && lang === 'en'" rows="3" auto-resize fluid @update:model-value="v => set(lang, v ?? '')" />
      <InputText v-else :model-value="modelValue?.[lang] ?? ''" :dir="lang === 'ar' ? 'rtl' : 'ltr'" :invalid="invalid && lang === 'en'" fluid @update:model-value="v => set(lang, v ?? '')" />
    </div>
  </div>
</template>
