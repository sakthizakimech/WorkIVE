<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import SelectButton from 'primevue/selectbutton'
import Paginator from 'primevue/paginator'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import { http } from '@/api/http'
import type { Notification } from '@/api/types'
import { fmtDateTime } from '@/utils/format'
import { useNotifications } from '@/stores/notifications'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
const router = useRouter()
const store = useNotifications()
const items = ref<Notification[]>([])
const total = ref(0)
const page = ref(1)
const unreadOnly = ref(false)
const modes = [{ label: t('common.all'), value: false }, { label: t('notifications.unread'), value: true }]
async function load() {
  const r = await http.get<{ items: Notification[]; totalCount: number }>('/notifications', { unreadOnly: unreadOnly.value, page: page.value, pageSize: 20 })
  items.value = r.items; total.value = r.totalCount
}
onMounted(load)
async function open(n: Notification) {
  if (!n.isRead) { await store.markRead([n.id]); n.isRead = true }
  if (n.link) router.push(n.link)
}
async function markAll() { await store.markRead(items.value.filter(n => !n.isRead).map(n => n.id)); load() }
</script>

<template>
  <div class="mx-auto max-w-3xl">
    <PageHeader :title="$t('nav.notifications')">
      <SelectButton v-model="unreadOnly" :options="modes" option-label="label" option-value="value" :allow-empty="false" @update:model-value="page = 1; load()" />
      <Button :label="$t('notifications.markAllRead')" icon="pi pi-check" text :disabled="!items.some(n => !n.isRead)" @click="markAll" />
    </PageHeader>
    <EmptyState v-if="!items.length" icon="pi pi-bell" :title="$t('notifications.empty')" />
    <div v-else class="hcm-card divide-y divide-surface-200 !p-0 dark:divide-surface-700">
      <button v-for="n in items" :key="n.id" type="button" class="flex w-full gap-3 p-4 text-start hover:bg-surface-50 dark:hover:bg-surface-800" @click="open(n)">
        <span class="mt-1.5 h-2 w-2 shrink-0 rounded-full" :class="n.isRead ? 'bg-transparent' : 'bg-primary-500'" />
        <span class="min-w-0 flex-1">
          <span class="block" :class="n.isRead ? '' : 'font-semibold'">{{ n.title }}</span>
          <span class="block text-sm text-surface-600 dark:text-surface-300">{{ n.body }}</span>
          <span class="mt-1 block text-xs text-surface-400">{{ fmtDateTime(n.createdAt) }}</span>
        </span>
        <i v-if="n.link" class="pi pi-angle-right self-center text-surface-400 rtl:rotate-180" />
      </button>
    </div>
    <Paginator v-if="total > 20" :rows="20" :total-records="total" :first="(page - 1) * 20" @page="e => { page = e.page + 1; load() }" />
  </div>
</template>
