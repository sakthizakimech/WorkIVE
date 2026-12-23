<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Tag from 'primevue/tag'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import FieldInput from '@/components/FieldInput.vue'
import { http } from '@/api/http'
import type { Model } from '@/resources/types'
import { useNotify } from '@/composables/useNotify'

const router = useRouter()
const notify = useNotify()
const defs = ref<Model[]>([])
const subjectType = ref<string | null>(null)
const load = async () => (defs.value = (await notify.attempt(() => http.get<Model[]>('/workflow/definitions', { subjectType: subjectType.value }))) ?? [])
onMounted(load)
const sorted = computed(() => [...defs.value].sort((a, b) => a.subjectType.localeCompare(b.subjectType) || b.priority - a.priority))
async function remove(d: Model) {
  if (!(await notify.ask('common.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/workflow/definitions/${d.id}`), 'common.deleted')) !== undefined) load()
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.workflows')" :subtitle="$t('admin.workflowsSubtitle')">
      <FieldInput v-model="subjectType" :field="{ key: 'subjectType', type: 'select', options: 'enum:WorkflowSubjectType', placeholder: $t('workflow.allTypes') }" class="!w-56" @update:model-value="load" />
      <Button :label="$t('admin.newWorkflow')" icon="pi pi-plus" @click="router.push('/admin/workflows/new')" />
    </PageHeader>
    <div class="hcm-card">
      <DataTable :value="sorted" size="small" row-hover class="cursor-pointer" row-group-mode="subheader" group-rows-by="subjectType" @row-click="e => router.push(`/admin/workflows/${e.data.id}`)">
        <template #groupheader="{ data }"><span class="font-semibold">{{ $t(`enums.WorkflowSubjectType.${data.subjectType}`) }}</span></template>
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column field="subjectType" />
        <Column :header="$t('fields.name')"><template #body="{ data }"><span class="font-medium">{{ data.name }}</span><span class="block text-xs text-surface-500">{{ data.code }} · v{{ data.version }}</span></template></Column>
        <Column :header="$t('admin.trigger')"><template #body="{ data }"><code v-if="data.triggerCondition" class="text-xs" dir="ltr">{{ data.triggerCondition }}</code><span v-else class="text-xs text-surface-500">{{ $t('admin.always') }}</span></template></Column>
        <Column field="priority" :header="$t('admin.priority')" />
        <Column :header="$t('admin.steps')"><template #body="{ data }">{{ data.steps.length }}</template></Column>
        <Column><template #body="{ data }"><Tag :value="data.isActive ? $t('common.active') : $t('common.inactive')" :severity="data.isActive ? 'success' : 'secondary'" /></template></Column>
        <Column body-class="text-end"><template #body="{ data }"><Button icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click.stop="remove(data)" /></template></Column>
      </DataTable>
    </div>
  </div>
</template>
