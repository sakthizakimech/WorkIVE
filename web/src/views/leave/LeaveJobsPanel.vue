<script setup lang="ts">
import { ref } from 'vue'
import Button from 'primevue/button'
import InputNumber from 'primevue/inputnumber'
import DatePicker from 'primevue/datepicker'
import { http } from '@/api/http'
import { isoDate } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const now = new Date()
const accrual = ref({ year: now.getFullYear(), month: now.getMonth() + 1 })
const cfYear = ref(now.getFullYear() - 1)
const expiryAsOf = ref<Date>(now)
const busy = ref<string | null>(null)
async function run(key: string, path: string, body: unknown) {
  if (!(await notify.ask('leave.confirmJob'))) return
  busy.value = key
  const n = await notify.attempt(() => http.post<number>(path, body))
  busy.value = null
  if (n !== undefined) notify.success('leave.jobDone', { count: n })
}
</script>

<template>
  <div class="grid gap-4 md:grid-cols-3">
    <div class="hcm-card space-y-3">
      <h3 class="font-semibold">{{ $t('leave.jobAccrual') }}</h3><p class="text-sm text-surface-500">{{ $t('leave.jobAccrualHint') }}</p>
      <div class="flex gap-2"><InputNumber v-model="accrual.year" :use-grouping="false" class="w-24" input-class="w-full" /><InputNumber v-model="accrual.month" :min="1" :max="12" class="w-20" input-class="w-full" /></div>
      <Button :label="$t('leave.run')" icon="pi pi-play" :loading="busy === 'a'" @click="run('a', '/leave/jobs/accrual', accrual)" />
    </div>
    <div class="hcm-card space-y-3">
      <h3 class="font-semibold">{{ $t('leave.jobCarryForward') }}</h3><p class="text-sm text-surface-500">{{ $t('leave.jobCarryForwardHint') }}</p>
      <InputNumber v-model="cfYear" :use-grouping="false" class="w-24" input-class="w-full" />
      <div><Button :label="$t('leave.run')" icon="pi pi-play" :loading="busy === 'c'" @click="run('c', '/leave/jobs/carry-forward', { fromYear: cfYear })" /></div>
    </div>
    <div class="hcm-card space-y-3">
      <h3 class="font-semibold">{{ $t('leave.jobExpiry') }}</h3><p class="text-sm text-surface-500">{{ $t('leave.jobExpiryHint') }}</p>
      <DatePicker v-model="expiryAsOf" date-format="dd M yy" />
      <div><Button :label="$t('leave.run')" icon="pi pi-play" :loading="busy === 'e'" @click="run('e', '/leave/jobs/carry-forward-expiry', { asOf: isoDate(expiryAsOf) })" /></div>
    </div>
  </div>
</template>
