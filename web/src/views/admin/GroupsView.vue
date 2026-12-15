<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Tag from 'primevue/tag'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import type { Model } from '@/resources/types'
import { loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

const router = useRouter()
const notify = useNotify()
const groups = ref<Model[]>([])
onMounted(async () => { groups.value = (await notify.attempt(() => http.get<Model[]>('/security/groups'))) ?? [] })
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.groups')" :subtitle="$t('admin.groupsSubtitle')"><Button :label="$t('admin.newGroup')" icon="pi pi-plus" @click="router.push('/admin/groups/new')" /></PageHeader>
    <div class="hcm-card">
      <DataTable :value="groups" size="small" row-hover class="cursor-pointer" @row-click="e => router.push(`/admin/groups/${e.data.id}`)">
        <Column :header="$t('fields.name')"><template #body="{ data }"><span class="font-medium">{{ loc(data.name) }}</span><span class="block text-xs text-surface-500">{{ data.code }}</span></template></Column>
        <Column field="description" :header="$t('fields.description')" />
        <Column :header="$t('admin.defaultScope')"><template #body="{ data }">{{ $t(`enums.DataScope.${data.defaultScope}`) }}</template></Column>
        <Column field="memberCount" :header="$t('admin.members')" />
        <Column field="permissionCount" :header="$t('admin.permissions')" />
        <Column><template #body="{ data }"><Tag v-if="data.isSystem" :value="$t('dashboard.system')" severity="secondary" /></template></Column>
      </DataTable>
    </div>
  </div>
</template>
