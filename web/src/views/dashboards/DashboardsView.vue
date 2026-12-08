<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Tag from 'primevue/tag'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import { http } from '@/api/http'
import type { Dashboard } from '@/api/types'
import { loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'

interface Summary { id: string; code: string; name: string; isPersonal: boolean; isPublished: boolean; isSystem: boolean }
const router = useRouter()
const notify = useNotify()
const session = useSession()
const mine = ref<Summary[]>([])
const managed = ref<Dashboard[]>([])
async function load() {
  mine.value = (await notify.attempt(() => http.get<Summary[]>('/dashboards'))) ?? []
  if (session.can(P.Dashboards.Publish)) managed.value = await http.get<Dashboard[]>('/dashboards/managed').catch(() => [])
}
onMounted(load)
const newDialog = ref(false)
const code = ref('')
function create() {
  const c = code.value.trim().toLowerCase().replace(/[^a-z0-9-]+/g, '-')
  if (c) router.push({ path: `/dashboards/${c}`, query: { edit: '1', new: '1' } })
}
async function remove(d: Dashboard) {
  if (!(await notify.ask('common.confirmDelete', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/dashboards/${d.id}`), 'common.deleted')) !== undefined) load()
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.dashboards')">
      <Button v-if="session.can(P.Dashboards.Customize)" :label="$t('dashboard.new')" icon="pi pi-plus" @click="code = ''; newDialog = true" />
    </PageHeader>
    <EmptyState v-if="!mine.length" icon="pi pi-th-large" :title="$t('dashboard.none')" />
    <div class="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
      <RouterLink v-for="d in mine" :key="d.id" :to="`/dashboards/${d.code}`" class="hcm-card flex items-center gap-3 transition hover:shadow-md">
        <div class="flex h-12 w-12 items-center justify-center rounded-xl bg-primary-50 text-primary-600 dark:bg-primary-900/30"><i class="pi pi-chart-bar text-xl" /></div>
        <div class="min-w-0 flex-1"><p class="font-medium">{{ d.name }}</p><p class="text-xs text-surface-500">{{ d.code }}</p></div>
        <Tag v-if="d.isPersonal" :value="$t('dashboard.personal')" severity="info" /><Tag v-else-if="d.isSystem" :value="$t('dashboard.system')" severity="secondary" />
      </RouterLink>
    </div>
    <template v-if="managed.length">
      <h3 class="mb-3 mt-8 font-semibold">{{ $t('dashboard.published') }}</h3>
      <div class="hcm-card divide-y divide-surface-100 !p-0 dark:divide-surface-800">
        <div v-for="d in managed" :key="d.id" class="flex items-center gap-3 p-3">
          <div class="min-w-0 flex-1"><p class="font-medium">{{ loc(d.name) }}</p><p class="text-xs text-surface-500">{{ d.code }} · {{ d.audience.length ? d.audience.join(', ') : $t('dashboard.everyone') }} · {{ $t('dashboard.priority', { n: d.priority }) }}</p></div>
          <Tag :value="d.isPublished ? $t('dashboard.live') : $t('dashboard.draft')" :severity="d.isPublished ? 'success' : 'secondary'" />
          <Button icon="pi pi-pencil" text rounded :aria-label="$t('common.edit')" @click="router.push({ path: `/dashboards/${d.code}`, query: { edit: '1', publish: '1' } })" />
          <Button v-if="!d.isSystem" icon="pi pi-trash" text rounded severity="danger" :aria-label="$t('common.delete')" @click="remove(d)" />
        </div>
      </div>
    </template>
    <Dialog v-model:visible="newDialog" modal :header="$t('dashboard.new')" :style="{ width: '26rem' }">
      <label class="hcm-label">{{ $t('fields.code') }}</label><InputText v-model="code" class="w-full" placeholder="my-team" @keyup.enter="create" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="newDialog = false" /><Button :label="$t('common.create')" :disabled="!code.trim()" @click="create" /></template>
    </Dialog>
  </div>
</template>
