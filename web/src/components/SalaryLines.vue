<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Select from 'primevue/select'
import InputNumber from 'primevue/inputnumber'
import { http } from '@/api/http'
import { resolveOptions, type Option } from '@/resources/options'
import { fmtMoney } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

export interface SalaryLine { componentCode: string | null; amount: number | null }
const lines = defineModel<SalaryLine[]>({ required: true })
const props = defineProps<{ currency?: string | null; disabled?: boolean }>()
const notify = useNotify()
const components = ref<Option[]>([])
const structures = ref<{ id: string; name: string; currency: string }[]>([])
const structureId = ref<string | null>(null)
const gross = ref<number | null>(null)
onMounted(async () => {
  components.value = await resolveOptions('payComponents').catch(() => [])
  structures.value = await http.get<typeof structures.value>('/payroll/structures').catch(() => [])
})
const total = computed(() => lines.value.reduce((s, l) => s + (l.amount ?? 0), 0))
async function applyStructure() {
  const preview = await notify.attempt(() => http.get<{ componentCode: string; type: string; amount: number }[]>(`/payroll/structures/${structureId.value}/preview`, { gross: gross.value }))
  if (preview) lines.value = preview.filter(p => p.type === 'Earning').map(p => ({ componentCode: p.componentCode, amount: p.amount }))
}
</script>

<template>
  <div>
    <div v-if="structures.length && !props.disabled" class="mb-3 flex flex-wrap items-end gap-2 rounded-lg bg-surface-50 p-3 dark:bg-surface-800">
      <div class="min-w-48 flex-1"><label class="hcm-label">{{ $t('payroll.salaryStructure') }}</label><Select v-model="structureId" :options="structures" option-label="name" option-value="id" class="w-full" /></div>
      <div class="w-40"><label class="hcm-label">{{ $t('payroll.gross') }}</label><InputNumber v-model="gross" :min="0" :max-fraction-digits="2" class="w-full" input-class="w-full" /></div>
      <Button :label="$t('payroll.applyStructure')" icon="pi pi-bolt" outlined :disabled="!structureId || !gross" @click="applyStructure" />
    </div>
    <div v-for="(l, i) in lines" :key="i" class="mb-2 flex gap-2">
      <Select v-model="l.componentCode" :options="components" option-label="label" option-value="value" filter :disabled="disabled" class="min-w-0 flex-1" :placeholder="$t('fields.componentCode')" />
      <InputNumber v-model="l.amount" :min="0" :max-fraction-digits="2" :disabled="disabled" class="w-40" input-class="w-full" />
      <Button v-if="!disabled" icon="pi pi-times" text rounded severity="secondary" :aria-label="$t('common.delete')" @click="lines.splice(i, 1)" />
    </div>
    <div class="flex items-center justify-between">
      <Button v-if="!disabled" :label="$t('payroll.addComponent')" icon="pi pi-plus" text size="small" @click="lines.push({ componentCode: null, amount: null })" />
      <span class="ms-auto text-sm font-semibold">{{ $t('payroll.monthlyGross') }}: {{ fmtMoney(total, currency) }}</span>
    </div>
  </div>
</template>
