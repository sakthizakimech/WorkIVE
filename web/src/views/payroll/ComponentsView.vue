<script setup lang="ts">
import { ref } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Textarea from 'primevue/textarea'
import Message from 'primevue/message'
import PageHeader from '@/components/PageHeader.vue'
import ResourcePage from '@/components/ResourcePage.vue'
import { resources } from '@/resources/registry'
import { http } from '@/api/http'
import { fmtNumber } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'

const notify = useNotify()
const formula = ref('BASIC * 0.05')
const vars = ref('BASIC=10000\nHRA=4000\nWORKING_DAYS=30\nPAID_DAYS=30')
const result = ref<{ isValid: boolean; result: number | null; error: string | null } | null>(null)
async function test() {
  const variables = Object.fromEntries(vars.value.split('\n').map(l => l.split('=').map(s => s.trim())).filter(p => p.length === 2 && p[0]).map(([k, v]) => [k, Number(v)]))
  result.value = (await notify.attempt(() => http.post<typeof result.value>('/payroll/components/test-formula', { formula: formula.value, variables }))) ?? null
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.payComponents')" />
    <div class="grid gap-4 xl:grid-cols-3">
      <div class="xl:col-span-2"><ResourcePage :config="resources.payComponents" embedded /></div>
      <div class="hcm-card h-fit space-y-3">
        <h3 class="font-semibold">{{ $t('payroll.formulaTester') }}</h3>
        <p class="text-sm text-surface-500">{{ $t('payroll.formulaHint') }}</p>
        <div><label class="hcm-label">{{ $t('fields.formula') }}</label><InputText v-model="formula" class="w-full font-mono" dir="ltr" /></div>
        <div><label class="hcm-label">{{ $t('payroll.variables') }}</label><Textarea v-model="vars" rows="5" class="w-full font-mono text-sm" dir="ltr" /></div>
        <Button :label="$t('payroll.evaluate')" icon="pi pi-bolt" @click="test" />
        <Message v-if="result" :severity="result.isValid ? 'success' : 'error'" :closable="false">{{ result.isValid ? `= ${fmtNumber(Number(result.result), 4)}` : result.error }}</Message>
      </div>
    </div>
  </div>
</template>
