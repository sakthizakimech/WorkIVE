<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import MultiSelect from 'primevue/multiselect'
import InputNumber from 'primevue/inputnumber'
import DatePicker from 'primevue/datepicker'
import { http } from '@/api/http'
import { resolveOptions, type Option } from '@/resources/options'
import { fmtDate, isoDate, parseDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

interface Split { costCenterId: string | null; percent: number | null; dimensionValues: string[] }
interface Allocation { id: string; effectiveFrom: string; effectiveTo: string | null; splits: Split[]; note: string | null }

const props = defineProps<{ employeeId: string; canEdit: boolean }>()
const notify = useNotify()
const allocations = ref<Allocation[]>([])
const costCenters = ref<Option[]>([])
const values = ref<Option[]>([])
const label = (list: Option[], id: string | null) => list.find(o => o.value === id)?.label ?? '—'

async function load() {
  allocations.value = await http.get<Allocation[]>(`/payroll/cost-allocations/${props.employeeId}`).catch(() => [])
}
onMounted(async () => {
  await load()
  ;[costCenters.value, values.value] = await Promise.all([resolveOptions('costCenters').catch(() => []), resolveOptions('dimensionValues').catch(() => [])])
})
const today = isoDate(new Date())!
const current = computed(() => allocations.value.find(a => a.effectiveFrom <= today && (!a.effectiveTo || a.effectiveTo >= today)) ?? null)
const upcoming = computed(() => allocations.value.filter(a => a.effectiveFrom > today))

const editing = ref(false)
const from = ref<Date | null>(new Date())
const splits = ref<Split[]>([])
const total = computed(() => splits.value.reduce((s, x) => s + (x.percent ?? 0), 0))
function edit() {
  const base = upcoming.value[0] ?? current.value
  splits.value = base ? base.splits.map(s => ({ costCenterId: s.costCenterId, percent: s.percent, dimensionValues: [...(s.dimensionValues ?? [])] })) : [{ costCenterId: null, percent: 100, dimensionValues: [] }, { costCenterId: null, percent: null, dimensionValues: [] }]
  from.value = base && base.effectiveFrom > today ? parseDate(base.effectiveFrom) : new Date()
  editing.value = true
}
async function save(clear = false) {
  const body = { employeeId: props.employeeId, effectiveFrom: isoDate(from.value), splits: clear ? [] : splits.value.filter(s => s.percent).map(s => ({ ...s, dimensionValues: s.dimensionValues.length ? s.dimensionValues : null })) }
  if ((await notify.attempt(() => http.post(`/payroll/cost-allocations/${props.employeeId}`, body), 'common.saved')) !== undefined) { editing.value = false; load() }
}
</script>

<template>
  <div class="hcm-card">
    <div class="mb-2 flex items-center justify-between">
      <h3 class="font-semibold">{{ $t('payroll.costAllocation') }}</h3>
      <Button v-if="canEdit" :label="$t('payroll.editAllocation')" icon="pi pi-percentage" size="small" text @click="edit" />
    </div>
    <p v-if="!current && !upcoming.length" class="text-sm text-surface-500">{{ $t('payroll.noAllocation') }}</p>
    <div v-for="a in [current, ...upcoming].filter(Boolean) as Allocation[]" :key="a.id" class="mb-2 text-sm">
      <p class="mb-1 text-xs text-surface-500">{{ fmtDate(a.effectiveFrom) }}<template v-if="a.effectiveTo"> – {{ fmtDate(a.effectiveTo) }}</template></p>
      <div v-for="(s, i) in a.splits" :key="i" class="flex justify-between gap-2 border-t border-surface-100 py-1 dark:border-surface-800">
        <span>{{ label(costCenters, s.costCenterId) }}<span v-if="s.dimensionValues?.length" class="text-surface-500"> · {{ s.dimensionValues.map(v => label(values, v)).join(', ') }}</span></span>
        <span class="font-medium tabular-nums">{{ s.percent }}%</span>
      </div>
    </div>

    <Dialog v-model:visible="editing" :header="$t('payroll.costAllocation')" modal :style="{ width: '46rem' }">
      <p class="mb-3 text-sm text-surface-500">{{ $t('payroll.costAllocationHint') }}</p>
      <div class="mb-3 w-48"><label class="hcm-label">{{ $t('fields.effectiveFrom') }}</label><DatePicker v-model="from" date-format="dd/mm/yy" class="w-full" /></div>
      <div v-for="(s, i) in splits" :key="i" class="mb-2 flex items-end gap-2">
        <div class="w-48"><label v-if="i === 0" class="hcm-label">{{ $t('fields.costCenterId') }}</label><Select v-model="s.costCenterId" :options="costCenters" option-label="label" option-value="value" filter show-clear class="w-full" /></div>
        <div class="flex-1"><label v-if="i === 0" class="hcm-label">{{ $t('fields.dimensionValues') }}</label><MultiSelect v-model="s.dimensionValues" :options="values" option-label="label" option-value="value" filter display="chip" class="w-full" /></div>
        <div class="w-28"><label v-if="i === 0" class="hcm-label">{{ $t('fields.percent') }}</label><InputNumber v-model="s.percent" :min="0" :max="100" :max-fraction-digits="2" suffix="%" class="w-full" input-class="w-full" /></div>
        <Button icon="pi pi-times" text rounded severity="danger" :aria-label="$t('common.remove')" @click="splits.splice(i, 1)" />
      </div>
      <div class="flex items-center justify-between">
        <Button :label="$t('payroll.addSplit')" icon="pi pi-plus" text size="small" @click="splits.push({ costCenterId: null, percent: null, dimensionValues: [] })" />
        <span class="text-sm" :class="Math.abs(total - 100) < 0.01 ? 'text-green-600' : 'text-red-600'">{{ $t('payroll.percentTotal') }}: {{ total }}%</span>
      </div>
      <template #footer>
        <Button :label="$t('payroll.clearAllocation')" text severity="secondary" @click="save(true)" />
        <Button :label="$t('common.cancel')" text @click="editing = false" />
        <Button :label="$t('common.save')" icon="pi pi-check" :disabled="Math.abs(total - 100) >= 0.01 || !from" @click="save()" />
      </template>
    </Dialog>
  </div>
</template>
