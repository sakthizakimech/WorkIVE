<script setup lang="ts">
import Avatar from 'primevue/avatar'
import Button from 'primevue/button'
import { initials } from '@/utils/format'

interface OrgNode { employeeId: string; name: string; jobTitle: string; photoUrl: string | null; departmentName: string | null; directReports: number }
/** One node of the org chart and, when expanded, its direct reports (recursive). */
const props = defineProps<{ node: OrgNode; children: (id: string) => OrgNode[]; expanded: Set<string> }>()
const emit = defineEmits<{ toggle: [string] }>()
</script>

<template>
  <div class="flex flex-col items-center">
    <div :id="`org-${node.employeeId}`" class="relative w-52 rounded-xl border border-surface-200 bg-surface-0 p-3 text-center shadow-sm dark:border-surface-700 dark:bg-surface-900">
      <Avatar :image="node.photoUrl ?? undefined" :label="node.photoUrl ? undefined : initials(node.name)" shape="circle" class="!bg-primary-100 !text-primary-700" />
      <RouterLink :to="`/employees/${node.employeeId}`" class="mt-1 block truncate font-medium hover:text-primary-600">{{ node.name }}</RouterLink>
      <p class="truncate text-xs text-surface-500">{{ node.jobTitle }}</p>
      <p v-if="node.departmentName" class="truncate text-[11px] text-surface-400">{{ node.departmentName }}</p>
      <Button v-if="props.children(node.employeeId).length" size="small" rounded outlined :label="String(props.children(node.employeeId).length)" :icon="expanded.has(node.employeeId) ? 'pi pi-minus' : 'pi pi-plus'"
        class="!absolute -bottom-4 left-1/2 -translate-x-1/2 !bg-surface-0 !px-2 !py-0.5 !text-xs dark:!bg-surface-900" @click="emit('toggle', node.employeeId)" />
    </div>
    <div v-if="expanded.has(node.employeeId) && props.children(node.employeeId).length" class="mt-6 flex gap-4 border-t border-surface-300 pt-6 dark:border-surface-600">
      <OrgBranch v-for="k in props.children(node.employeeId)" :key="k.employeeId" :node="k" :children="children" :expanded="expanded" @toggle="id => emit('toggle', id)" />
    </div>
  </div>
</template>
