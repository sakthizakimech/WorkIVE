<script setup lang="ts">
import { ref, watch } from 'vue'
import AutoComplete from 'primevue/autocomplete'
import Avatar from 'primevue/avatar'
import { http } from '@/api/http'
import type { EmployeeLite } from '@/api/types'
import { initials } from '@/utils/format'

/** Employee (or user) search box bound to an id. mode="user" binds the employee's login user id. */
const props = withDefaults(defineProps<{ modelValue: string | null | undefined; mode?: 'employee' | 'user'; placeholder?: string; invalid?: boolean; disabled?: boolean }>(), { mode: 'employee' })
const emit = defineEmits<{ 'update:modelValue': [string | null]; select: [EmployeeLite | null] }>()

const selected = ref<EmployeeLite | { id: string; displayName: string; employeeNumber?: string; userId?: string } | null>(null)
const suggestions = ref<EmployeeLite[]>([])

async function search(e: { query: string }) {
  if (props.mode === 'user') {
    const res = await http.get<{ items: { userId: string; displayName: string; email: string; employeeId: string | null }[] }>('/security/users', { search: e.query, pageSize: 20, active: true })
    suggestions.value = res.items.map(u => ({ id: u.employeeId ?? u.userId, userId: u.userId, displayName: u.displayName, employeeNumber: u.email, jobTitle: '', photoUrl: null, departmentId: '' }))
  } else {
    suggestions.value = await http.get<EmployeeLite[]>('/employees/search', { search: e.query, take: 20 })
  }
}

watch(() => props.modelValue, async id => {
  const current = selected.value as { id?: string; userId?: string } | null
  const currentId = props.mode === 'user' ? current?.userId : current?.id
  if (!id) { selected.value = null; return }
  if (id === currentId) return
  if (props.mode === 'employee') {
    try {
      const e = await http.get<{ id: string; displayName: string; employeeNumber: string }>(`/employees/${id}`)
      selected.value = { id: e.id, displayName: e.displayName, employeeNumber: e.employeeNumber }
    } catch { selected.value = { id, displayName: id } }
  } else {
    try {
      const u = await http.get<{ user: { userId: string; displayName: string; email: string } }>(`/security/users/${id}`)
      selected.value = { id, userId: u.user.userId, displayName: u.user.displayName, employeeNumber: u.user.email }
    } catch { selected.value = { id, userId: id, displayName: id } }
  }
}, { immediate: true })

function onChange(v: unknown) {
  if (v && typeof v === 'object') {
    const e = v as EmployeeLite
    selected.value = e
    emit('update:modelValue', props.mode === 'user' ? e.userId : e.id)
    emit('select', e)
  } else if (!v) {
    selected.value = null
    emit('update:modelValue', null)
    emit('select', null)
  }
}
</script>

<template>
  <AutoComplete :model-value="selected" :suggestions="suggestions" option-label="displayName" :placeholder="placeholder ?? $t('common.searchPeople')"
    :invalid="invalid" :disabled="disabled" force-selection dropdown-mode="current" :delay="250" fluid @complete="search" @update:model-value="onChange">
    <template #option="{ option }">
      <div class="flex items-center gap-2">
        <Avatar :label="initials(option.displayName)" shape="circle" class="!h-7 !w-7 !bg-primary-100 !text-xs !text-primary-700" />
        <div class="min-w-0">
          <div class="truncate text-sm font-medium">{{ option.displayName }}</div>
          <div class="truncate text-xs text-surface-500">{{ option.employeeNumber }}<template v-if="option.jobTitle"> · {{ option.jobTitle }}</template></div>
        </div>
      </div>
    </template>
  </AutoComplete>
</template>
