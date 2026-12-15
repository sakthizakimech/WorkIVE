<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import FieldInput from './FieldInput.vue'
import type { FieldDef, Model } from '@/resources/types'

/** Renders a list of field definitions in a responsive two-column grid, with server validation messages. */
const props = defineProps<{ fields: FieldDef[]; model: Model; errors?: Record<string, string>; isEdit?: boolean }>()
const { t, te } = useI18n()
const labelOf = (f: FieldDef) => (f.label ? (te(f.label) ? t(f.label) : f.label) : t(`fields.${f.key}`))
const visible = (f: FieldDef) => !f.showWhen || f.showWhen(props.model)
</script>

<template>
  <div class="grid grid-cols-1 gap-x-4 gap-y-4 sm:grid-cols-2">
    <template v-for="(f, i) in fields" :key="`${f.key}:${i}`">
      <div v-if="visible(f)" :class="f.span === 2 || ['localized', 'textarea', 'json', 'code', 'multiselect', 'tags'].includes(f.type ?? '') ? 'sm:col-span-2' : ''">
        <div v-if="f.type === 'bool'" class="flex items-center justify-between gap-3 rounded-lg border border-surface-200 px-3 py-2 dark:border-surface-700">
          <label :for="f.key" class="text-sm text-surface-700 dark:text-surface-200">{{ labelOf(f) }}</label>
          <FieldInput :id="f.key" v-model="model[f.key]" :field="f" :model="model" :disabled="f.disabledWhen?.(model, !!isEdit)" />
        </div>
        <template v-else>
          <label :for="f.key" class="mb-1 block text-sm font-medium text-surface-700 dark:text-surface-200">
            {{ labelOf(f) }}<span v-if="f.required" class="text-red-500"> *</span>
          </label>
          <FieldInput :id="f.key" v-model="model[f.key]" :field="f" :model="model" :invalid="!!errors?.[f.key]" :disabled="f.disabledWhen?.(model, !!isEdit)" />
          <small v-if="errors?.[f.key]" class="mt-1 block text-red-500">{{ errors[f.key] }}</small>
          <small v-else-if="f.hint" class="mt-1 block text-surface-500">{{ $t(f.hint) }}</small>
        </template>
      </div>
    </template>
  </div>
</template>
