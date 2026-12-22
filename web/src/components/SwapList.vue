<script setup lang="ts">
import Button from 'primevue/button'
import { http } from '@/api/http'
import type { ShiftSwap } from '@/api/types'
import { fmtDate } from '@/utils/format'
import StatusTag from '@/components/StatusTag.vue'
import { useNotify } from '@/composables/useNotify'

/** Shift swaps with the answers open to the reader: the colleague's (default) or the planner's (approve). */
defineProps<{ swaps: ShiftSwap[]; approve?: boolean }>()
const emit = defineEmits<{ changed: [] }>()
const notify = useNotify()
async function send(path: string, body: unknown) { if ((await notify.attempt(() => http.post(path, body), 'attendance.swap.answered')) !== undefined) emit('changed') }
const answer = (s: ShiftSwap, accept: boolean) => send(`/me/roster/swaps/${s.id}/answer`, { swapId: s.id, accept })
const cancel = (s: ShiftSwap) => send(`/me/roster/swaps/${s.id}/cancel`, { swapId: s.id })
const decide = (s: ShiftSwap, approve: boolean) => send(`/attendance/roster/swaps/${s.id}/decision`, { swapId: s.id, approve })
</script>

<template>
  <ul class="divide-y divide-surface-100 dark:divide-surface-800">
    <li v-for="s in swaps" :key="s.id" class="flex flex-wrap items-center gap-2 py-2 text-sm">
      <div class="min-w-0 flex-1">
        <p>{{ $t('attendance.swap.wants', { name: s.requester.name, shift: s.requester.shiftName ?? $t('attendance.swap.shift'), date: fmtDate(s.requester.date) }) }}
          <template v-if="s.returnDate"> {{ $t('attendance.swap.withReturn', { shift: s.returnShiftName ?? '', date: fmtDate(s.returnDate) }) }}</template></p>
        <p class="text-xs text-surface-500">{{ s.colleagueName ? $t('attendance.swap.withColleague', { name: s.colleagueName }) : $t('attendance.swap.open') }}<template v-if="s.reason"> · {{ s.reason }}</template><template v-if="s.decisionNote"> · {{ s.decisionNote }}</template></p>
      </div>
      <StatusTag :value="s.status" enum-name="ShiftSwapStatus" />
      <template v-if="approve"><Button :label="$t('workflow.approve')" size="small" @click="decide(s, true)" /><Button :label="$t('workflow.reject')" size="small" severity="danger" text @click="decide(s, false)" /></template>
      <template v-else-if="s.canAnswer"><Button :label="$t('attendance.swap.accept')" size="small" @click="answer(s, true)" /><Button v-if="s.colleagueId" :label="$t('attendance.swap.decline')" size="small" severity="danger" text @click="answer(s, false)" /></template>
      <Button v-else-if="s.isMine && ['AwaitingColleague', 'AwaitingApproval'].includes(s.status)" :label="$t('attendance.swap.cancel')" size="small" severity="secondary" text @click="cancel(s)" />
    </li>
  </ul>
</template>
