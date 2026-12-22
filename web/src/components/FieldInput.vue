<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import Textarea from 'primevue/textarea'
import ToggleSwitch from 'primevue/toggleswitch'
import DatePicker from 'primevue/datepicker'
import Select from 'primevue/select'
import MultiSelect from 'primevue/multiselect'
import Password from 'primevue/password'
import ColorPicker from 'primevue/colorpicker'
import AutoComplete from 'primevue/autocomplete'
import FileUpload from 'primevue/fileupload'
import EmployeePicker from './EmployeePicker.vue'
import LocalizedInput from './LocalizedInput.vue'
import type { FieldDef, Model } from '@/resources/types'
import { resolveOptions, type Option } from '@/resources/options'
import { isoDate, parseDate } from '@/utils/format'
import { http } from '@/api/http'

const props = defineProps<{ field: FieldDef; modelValue: unknown; model?: Model; invalid?: boolean; disabled?: boolean }>()
const emit = defineEmits<{ 'update:modelValue': [unknown] }>()
const v = computed({ get: () => props.modelValue, set: val => emit('update:modelValue', val) })
const type = computed(() => props.field.type ?? 'text')

const options = ref<Option[]>([])
const loadingOptions = ref(false)
async function loadOptions() {
  if (!props.field.options) return
  loadingOptions.value = true
  try { options.value = await resolveOptions(props.field.options, props.model) } finally { loadingOptions.value = false }
}
onMounted(loadOptions)
if (props.field.dependsOn) watch(() => props.model?.[props.field.dependsOn!], loadOptions)

// Dates travel as yyyy-MM-dd (DateOnly) or ISO strings (DateTime); times as HH:mm:ss (TimeOnly).
const dateValue = computed({
  get: () => (typeof v.value === 'string' ? parseDate(v.value) : (v.value as Date | null)),
  set: (d: Date | null) => (v.value = type.value === 'datetime' ? d?.toISOString() ?? null : isoDate(d))
})
const timeValue = computed({
  get: () => {
    if (typeof v.value !== 'string' || !v.value) return null
    const [h, m] = v.value.split(':').map(Number)
    const d = new Date(); d.setHours(h, m, 0, 0); return d
  },
  set: (d: Date | null) => (v.value = d ? `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}:00` : null)
})
const colorValue = computed({ get: () => String(v.value ?? '').replace('#', ''), set: (c: string) => (v.value = c ? `#${c}` : null) })
const jsonText = computed({
  get: () => (typeof v.value === 'string' ? v.value : v.value == null ? '' : JSON.stringify(v.value, null, 2)),
  set: (s: string) => (v.value = s)
})
const tagSuggestions = ref<string[]>([])

const uploading = ref(false)
async function upload(e: { files: File | File[] }) {
  const file = Array.isArray(e.files) ? e.files[0] : e.files
  uploading.value = true
  try {
    const stored = await http.upload<{ id: string }>('/files', file, { category: props.field.key })
    v.value = stored.id
  } finally { uploading.value = false }
}
</script>

<template>
  <LocalizedInput v-if="type === 'localized'" v-model="v as any" :invalid="invalid" />
  <Textarea v-else-if="type === 'textarea'" v-model="v as any" :rows="field.rows ?? 3" :invalid="invalid" :disabled="disabled" auto-resize fluid :placeholder="field.placeholder" />
  <Textarea v-else-if="type === 'json' || type === 'code'" v-model="jsonText" :rows="field.rows ?? 8" :invalid="invalid" :disabled="disabled" class="font-mono !text-xs" fluid spellcheck="false" dir="ltr" />
  <InputNumber v-else-if="type === 'number'" v-model="v as any" :min="field.min" :max="field.max" :step="field.step ?? 1" :use-grouping="false" show-buttons button-layout="horizontal" :invalid="invalid" :disabled="disabled" fluid>
    <template #incrementbuttonicon><span class="pi pi-plus" /></template>
    <template #decrementbuttonicon><span class="pi pi-minus" /></template>
  </InputNumber>
  <InputNumber v-else-if="type === 'decimal' || type === 'money'" v-model="v as any" :min="field.min" :max="field.max" :min-fraction-digits="type === 'money' ? 2 : 0" :max-fraction-digits="4" :invalid="invalid" :disabled="disabled" fluid />
  <ToggleSwitch v-else-if="type === 'bool'" v-model="v as any" :disabled="disabled" />
  <DatePicker v-else-if="type === 'date' || type === 'datetime'" v-model="dateValue" :show-time="type === 'datetime'" hour-format="24" date-format="dd/mm/yy" show-icon show-button-bar :invalid="invalid" :disabled="disabled" fluid />
  <DatePicker v-else-if="type === 'time'" v-model="timeValue" time-only hour-format="24" :invalid="invalid" :disabled="disabled" fluid />
  <Select v-else-if="type === 'select'" v-model="v" :options="options" option-label="label" option-value="value" :loading="loadingOptions" :invalid="invalid" :disabled="disabled"
    :filter="options.length > 8" show-clear fluid :placeholder="field.placeholder ?? $t('common.select')">
    <template #option="{ option }"><span class="flex items-center gap-2"><span v-if="option.color" class="h-3 w-3 rounded-full" :style="{ background: option.color }" />{{ option.label }}</span></template>
  </Select>
  <MultiSelect v-else-if="type === 'multiselect'" v-model="v as any" :options="options" option-label="label" option-value="value" :loading="loadingOptions" :invalid="invalid" :disabled="disabled"
    filter display="chip" :max-selected-labels="6" fluid :placeholder="field.placeholder ?? $t('common.select')" />
  <AutoComplete v-else-if="type === 'tags'" v-model="v as any" multiple :typeahead="false" :suggestions="tagSuggestions" fluid :invalid="invalid" :disabled="disabled"
    :placeholder="field.placeholder ?? $t('common.typeAndEnter')" @complete="e => (tagSuggestions = e.query ? [e.query] : [])" />
  <EmployeePicker v-else-if="type === 'employee' || type === 'user'" v-model="v as any" :mode="type === 'user' ? 'user' : 'employee'" :invalid="invalid" :disabled="disabled" />
  <Password v-else-if="type === 'password'" v-model="v as any" toggle-mask :feedback="false" :invalid="invalid" :disabled="disabled" fluid />
  <div v-else-if="type === 'color'" class="flex items-center gap-2">
    <ColorPicker v-model="colorValue" :disabled="disabled" />
    <InputText v-model="v as any" class="w-32 font-mono" :invalid="invalid" :disabled="disabled" dir="ltr" />
  </div>
  <div v-else-if="type === 'file'" class="flex items-center gap-3">
    <FileUpload mode="basic" auto custom-upload :choose-label="v ? $t('common.replaceFile') : $t('common.chooseFile')" :disabled="disabled || uploading" @uploader="upload" />
    <span v-if="v" class="text-xs text-green-600"><i class="pi pi-check" /> {{ $t('common.uploaded') }}</span>
  </div>
  <InputText v-else v-model="v as any" :type="type === 'email' ? 'email' : type === 'url' ? 'url' : 'text'" :invalid="invalid" :disabled="disabled" fluid
    :placeholder="field.placeholder" :dir="type === 'email' || type === 'url' ? 'ltr' : undefined" />
</template>
