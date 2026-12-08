<script setup lang="ts">
import { ref, watch } from 'vue'
import Dialog from 'primevue/dialog'
import Button from 'primevue/button'
import Textarea from 'primevue/textarea'
import Timeline from 'primevue/timeline'
import Skeleton from 'primevue/skeleton'
import StatusTag from './StatusTag.vue'
import { http } from '@/api/http'
import type { WorkflowInstance } from '@/api/types'
import { fmtDateTime } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

/** Approval trail of one workflow instance, with approve / reject / return / comment / cancel where allowed. */
const props = defineProps<{ instanceId: string | null }>()
const emit = defineEmits<{ close: []; changed: [] }>()
const notify = useNotify()
const instance = ref<WorkflowInstance | null>(null)
const comment = ref('')
const busy = ref(false)

watch(() => props.instanceId, async id => {
  instance.value = null
  comment.value = ''
  if (id) instance.value = await notify.attempt(() => http.get<WorkflowInstance>(`/workflow/instances/${id}`)) ?? null
}, { immediate: true })

async function decide(decision: 'Approve' | 'Reject' | 'Return' | 'Cancel' | 'Resubmit') {
  if (!instance.value) return
  if ((decision === 'Reject' || decision === 'Return') && !comment.value.trim()) return notify.error(new Error('workflow.commentRequired'))
  busy.value = true
  const ok = await notify.attempt(() => http.post(`/workflow/instances/${instance.value!.id}/decision`, { decision, comment: comment.value || null, attachments: [] }), `workflow.done.${decision}`)
  busy.value = false
  if (ok !== undefined) { emit('changed'); emit('close') }
}
async function addComment() {
  if (!comment.value.trim() || !instance.value) return
  await notify.attempt(() => http.post(`/workflow/instances/${instance.value!.id}/comments`, { comment: comment.value, attachments: [] }), 'workflow.commented')
  comment.value = ''
  instance.value = await http.get<WorkflowInstance>(`/workflow/instances/${instance.value.id}`)
}
const icon = (a: string) => ({ Submitted: 'pi pi-send', Approved: 'pi pi-check', AutoApproved: 'pi pi-check', Rejected: 'pi pi-times', Returned: 'pi pi-undo', Cancelled: 'pi pi-ban', Delegated: 'pi pi-share-alt', Escalated: 'pi pi-arrow-up', Commented: 'pi pi-comment', Completed: 'pi pi-flag', Resubmitted: 'pi pi-refresh', Skipped: 'pi pi-forward' } as Record<string, string>)[a] ?? 'pi pi-circle'
const color = (a: string) => (['Approved', 'AutoApproved', 'Completed'].includes(a) ? 'bg-green-500' : ['Rejected', 'Cancelled'].includes(a) ? 'bg-red-500' : a === 'Returned' ? 'bg-amber-500' : 'bg-primary-500')
</script>

<template>
  <Dialog :visible="!!instanceId" modal :header="instance?.title ?? $t('workflow.request')" :style="{ width: '40rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="v => !v && emit('close')">
    <div v-if="!instance" class="space-y-2"><Skeleton height="1.5rem" /><Skeleton height="6rem" /></div>
    <div v-else class="space-y-4">
      <div class="flex flex-wrap items-center justify-between gap-2">
        <p class="text-sm text-surface-500">{{ instance.summary }}</p>
        <StatusTag :value="instance.status" enum-name="WorkflowStatus" />
      </div>
      <div class="flex gap-1">
        <div v-for="n in instance.totalSequences" :key="n" class="h-1.5 flex-1 rounded-full"
          :class="n < instance.currentSequence || instance.status === 'Approved' ? 'bg-green-500' : n === instance.currentSequence && ['Submitted', 'InProgress'].includes(instance.status) ? 'bg-primary-400' : 'bg-surface-200 dark:bg-surface-700'" />
      </div>
      <div v-if="instance.tasks.some(t => t.status === 'Pending')" class="rounded-lg bg-surface-50 p-3 text-sm dark:bg-surface-800">
        <span class="font-medium">{{ $t('workflow.waitingOn') }}:</span>
        {{ instance.tasks.filter(t => t.status === 'Pending').map(t => `${t.assigneeName ?? '—'} (${t.stepName})`).join(', ') }}
      </div>
      <Timeline :value="instance.history" class="!-ms-2">
        <template #marker="{ item }"><span class="flex h-7 w-7 items-center justify-center rounded-full text-white" :class="color(item.action)"><i :class="icon(item.action)" class="text-xs" /></span></template>
        <template #content="{ item }">
          <div class="pb-3">
            <p class="text-sm"><span class="font-medium">{{ item.userName ?? $t('workflow.system') }}</span> · {{ $t(`workflow.actions.${item.action}`) }}</p>
            <p v-if="item.comment" class="mt-1 rounded bg-surface-50 p-2 text-sm dark:bg-surface-800">{{ item.comment }}</p>
            <p class="text-xs text-surface-400">{{ fmtDateTime(item.at) }}</p>
          </div>
        </template>
      </Timeline>
      <Textarea v-model="comment" :placeholder="$t('workflow.commentPlaceholder')" rows="2" auto-resize fluid />
    </div>
    <template #footer>
      <div v-if="instance" class="flex w-full flex-wrap justify-end gap-2">
        <Button :label="$t('workflow.comment')" icon="pi pi-comment" text :disabled="!comment.trim()" @click="addComment" />
        <Button v-if="instance.canCancel" :label="$t('workflow.cancelRequest')" severity="secondary" outlined :loading="busy" @click="decide('Cancel')" />
        <Button v-if="instance.canResubmit" :label="$t('workflow.resubmit')" icon="pi pi-refresh" :loading="busy" @click="decide('Resubmit')" />
        <template v-if="instance.canAct">
          <Button :label="$t('workflow.return')" severity="warn" outlined :loading="busy" @click="decide('Return')" />
          <Button :label="$t('workflow.reject')" severity="danger" :loading="busy" @click="decide('Reject')" />
          <Button :label="$t('workflow.approve')" severity="success" icon="pi pi-check" :loading="busy" @click="decide('Approve')" />
        </template>
      </div>
    </template>
  </Dialog>
</template>
