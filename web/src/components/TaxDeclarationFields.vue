<script setup lang="ts">
import InputNumber from 'primevue/inputnumber'
import ToggleSwitch from 'primevue/toggleswitch'

/** Indian investment declaration (old regime): amount per section, keyed as the API expects. */
const model = defineModel<Record<string, number>>({ required: true })
const sections: [string, string][] = [['80C', 's80C'], ['80CCD1B', 's80CCD1B'], ['80D', 's80D'], ['80E', 's80E'], ['80G', 's80G'], ['24B', 's24B'], ['RENT', 'rent']]
const set = (k: string, v: number | null) => { model.value = { ...model.value, [k]: v ?? 0 } }
</script>

<template>
  <div class="space-y-3">
    <div v-for="[key, label] in sections" :key="key" class="grid items-center gap-2 sm:grid-cols-[1fr_12rem]">
      <label :for="`decl-${key}`" class="text-sm">{{ $t(`tax.${label}`) }}</label>
      <InputNumber :model-value="model[key] ?? null" :input-id="`decl-${key}`" :min="0" :max-fraction-digits="0" fluid dir="ltr" @update:model-value="v => set(key, v)" />
    </div>
    <div class="flex items-center gap-3 pt-1">
      <ToggleSwitch :model-value="(model.METRO ?? 0) > 0" input-id="decl-metro" @update:model-value="v => set('METRO', v ? 1 : 0)" />
      <label for="decl-metro" class="text-sm">{{ $t('tax.metro') }}</label>
    </div>
  </div>
</template>
