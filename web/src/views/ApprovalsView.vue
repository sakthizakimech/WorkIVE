<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Checkbox from 'primevue/checkbox'
import Dialog from 'primevue/dialog'
import Select from 'primevue/select'
import Tag from 'primevue/tag'
import Textarea from 'primevue/textarea'
import PageHeader from '@/components/PageHeader.vue'
import EmptyState from '@/components/EmptyState.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import { http } from '@/api/http'
import type { CursorPage, InboxItem } from '@/api/types'
import { fmtDateTime, initials } from '@/utils/format'
import { enumOptions } from '@/resources/options'
import { useNotify } from '@/composables/useNotify'
import { useNotifications } from '@/stores/notifications'

const props = defineProps<{ subject?: string; embedded?: boolean }>()
const notify = useNotify()
const notifications = useNotifications()
const items = ref<InboxItem[]>([])
const cursor = ref<string | null>(null)
const hasMore = ref(false)
const loading = ref(false)
const subjectType = ref<string | null>(props.subject ?? null)
const selected = ref<string[]>([])
const openId = ref<string | null>(null)
const bulk = ref<{ decision: 'Approve' | 'Reject'; comment: string } | null>(null)
const subjectOptions = enumOptions('WorkflowSubjectType')

async function load(more = false) {
  loading.value = true
  try {
    const page = await http.get<CursorPage<InboxItem>>('/workflow/inbox', { subjectType: subjectType.value, cursor: more ? cursor.value : null, take: 25 })
    items.value = more ? [...items.value, ...page.items] : page.items
    cursor.value = page.nextCursor; hasMore.value = page.hasMore
    if (!more) selected.value = []
  } catch (e) { notify.error(e) } finally { loading.value = false }
}
onMounted(() => { load(); notifications.onNotification(() => load()) })

const allSelected = computed({
  get: () => items.value.length > 0 && selected.value.length === items.value.length,
  set: v => (selected.value = v ? items.value.map(i => i.instanceId) : [])
})
const bulkNeedsComment = computed(() => bulk.value?.decision === 'Reject' || items.value.some(i => selected.value.includes(i.instanceId) && i.requireComment))
async function runBulk() {
  if (!bulk.value) return
  const r = await notify.attempt(() => http.post<{ succeeded: number; errors: string[] }>('/workflow/inbox/bulk', { instanceIds: selected.value, decision: bulk.value!.decision, comment: bulk.value!.comment || null }))
  if (r) {
    if (r.errors.length) notify.warn('workflow.bulkPartial', r.errors.slice(0, 3).join(' '))
    else notify.success('workflow.bulkDone', { count: r.succeeded })
    bulk.value = null; load(); notifications.refreshInbox()
  }
}
function changed() { openId.value = null; load(); notifications.refreshInbox() }
</script>

<template>
  <div>
    <PageHeader v-if="!embedded" :title="$t('nav.approvals')" :subtitle="$t('workflow.inboxSubtitle')">
      <Select v-model="subjectType" :options="subjectOptions" option-label="label" option-value="value" show-clear :placeholder="$t('workflow.allTypes')" class="w-52" @update:model-value="load()" />
      <Button icon="pi pi-refresh" outlined :aria-label="$t('common.refresh')" :loading="loading" @click="load()" />
    </PageHeader>
    <div v-if="items.length" class="mb-3 flex flex-wrap items-center gap-3">
      <label class="flex items-center gap-2 text-sm"><Checkbox v-model="allSelected" binary /> {{ $t('common.selectAll') }}</label>
      <template v-if="selected.length">
        <span class="text-sm text-surface-500">{{ $t('common.selectedCount', { count: selected.length }) }}</span>
        <Button :label="$t('workflow.approve')" icon="pi pi-check" size="small" severity="success" @click="bulk = { decision: 'Approve', comment: '' }" />
        <Button :label="$t('workflow.reject')" icon="pi pi-times" size="small" severity="danger" outlined @click="bulk = { decision: 'Reject', comment: '' }" />
      </template>
    </div>
    <EmptyState v-if="!loading && !items.length" icon="pi pi-check-circle" :title="$t('workflow.inboxEmpty')" :message="$t('workflow.inboxEmptyHint')" />
    <div class="space-y-2">
      <div v-for="i in items" :key="i.taskId" class="hcm-card flex cursor-pointer items-start gap-3 !p-3 transition hover:shadow-md" @click="openId = i.instanceId">
        <Checkbox v-model="selected" :value="i.instanceId" @click.stop />
        <div class="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-primary-100 text-sm font-semibold text-primary-700 dark:bg-primary-900/40 dark:text-primary-200">{{ initials(i.initiatorName ?? '?') }}</div>
        <div class="min-w-0 flex-1">
          <div class="flex flex-wrap items-center gap-2">
            <p class="font-medium">{{ i.title }}</p>
            <Tag :value="$t(`enums.WorkflowSubjectType.${i.subjectType}`)" severity="secondary" class="!text-[11px]" />
            <Tag v-if="i.isOverdue" :value="$t('workflow.overdue')" severity="danger" class="!text-[11px]" />
          </div>
          <p v-if="i.summary" class="truncate text-sm text-surface-600 dark:text-surface-300">{{ i.summary }}</p>
          <p class="mt-1 text-xs text-surface-500">{{ i.initiatorName }} · {{ fmtDateTime(i.submittedAt) }} · {{ $t('workflow.stepOf', { step: i.stepName, n: i.sequence, total: i.totalSequences }) }}<template v-if="i.dueAt"> · {{ $t('workflow.due', { at: fmtDateTime(i.dueAt) }) }}</template></p>
        </div>
        <i class="pi pi-chevron-right mt-3 text-surface-400 rtl:rotate-180" />
      </div>
    </div>
    <div v-if="hasMore" class="mt-4 text-center"><Button :label="$t('common.loadMore')" text :loading="loading" @click="load(true)" /></div>

    <WorkflowDialog :instance-id="openId" @close="openId = null" @changed="changed" />
    <Dialog :visible="!!bulk" modal :header="bulk?.decision === 'Approve' ? $t('workflow.bulkApprove') : $t('workflow.bulkReject')" :style="{ width: '28rem' }" @update:visible="v => !v && (bulk = null)">
      <p class="mb-3 text-sm">{{ $t('common.selectedCount', { count: selected.length }) }}</p>
      <Textarea v-if="bulk" v-model="bulk.comment" rows="3" class="w-full" :placeholder="$t('workflow.comment')" />
      <template #footer>
        <Button :label="$t('common.cancel')" text severity="secondary" @click="bulk = null" />
        <Button :label="$t('common.confirm')" :severity="bulk?.decision === 'Approve' ? 'success' : 'danger'" :disabled="bulkNeedsComment && !bulk?.comment" @click="runBulk" />
      </template>
    </Dialog>
  </div>
</template>
