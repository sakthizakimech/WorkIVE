<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Popover from 'primevue/popover'
import OverlayBadge from 'primevue/overlaybadge'
import EmptyState from './EmptyState.vue'
import { useNotifications } from '@/stores/notifications'
import { fmtDateTime } from '@/utils/format'
import type { Notification } from '@/api/types'

const store = useNotifications()
const router = useRouter()
const panel = ref<InstanceType<typeof Popover> | null>(null)

async function open(n: Notification) {
  if (!n.isRead) await store.markRead([n.id])
  panel.value?.hide()
  if (n.link) router.push(n.link)
}
</script>

<template>
  <OverlayBadge v-if="store.unread" :value="store.unread > 99 ? '99+' : store.unread" severity="danger" size="small">
    <Button icon="pi pi-bell" text rounded severity="secondary" :aria-label="$t('nav.notifications')" @click="e => panel?.toggle(e)" />
  </OverlayBadge>
  <Button v-else icon="pi pi-bell" text rounded severity="secondary" :aria-label="$t('nav.notifications')" @click="e => panel?.toggle(e)" />
  <Popover ref="panel" class="w-[22rem] max-w-[94vw]">
    <div class="-m-1">
      <div class="mb-2 flex items-center justify-between">
        <span class="font-semibold">{{ $t('nav.notifications') }}</span>
        <Button v-if="store.unread" :label="$t('notifications.markAllRead')" text size="small" @click="store.markRead()" />
      </div>
      <div class="max-h-96 overflow-y-auto">
        <EmptyState v-if="!store.items.length" icon="pi pi-bell" :title="$t('notifications.empty')" />
        <button v-for="n in store.items" :key="n.id" type="button" class="flex w-full gap-3 rounded-lg p-2 text-start hover:bg-surface-100 dark:hover:bg-surface-800" @click="open(n)">
          <span class="mt-1.5 h-2 w-2 shrink-0 rounded-full" :class="n.isRead ? 'bg-transparent' : 'bg-primary-500'" />
          <span class="min-w-0">
            <span class="block text-sm font-medium">{{ n.title }}</span>
            <span class="block text-xs text-surface-500">{{ n.body }}</span>
            <span class="mt-0.5 block text-[11px] text-surface-400">{{ fmtDateTime(n.createdAt) }}</span>
          </span>
        </button>
      </div>
      <RouterLink to="/notifications" class="mt-2 block text-center text-sm text-primary-600 hover:underline" @click="panel?.hide()">{{ $t('notifications.viewAll') }}</RouterLink>
    </div>
  </Popover>
</template>
