<script setup lang="ts">
import { computed, onMounted, onBeforeUnmount, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Menu from 'primevue/menu'
import Dialog from 'primevue/dialog'
import Textarea from 'primevue/textarea'
import InputText from 'primevue/inputtext'
import ToggleSwitch from 'primevue/toggleswitch'
import Message from 'primevue/message'
import Skeleton from 'primevue/skeleton'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Steps from 'primevue/steps'
import PageHeader from '@/components/PageHeader.vue'
import StatusTag from '@/components/StatusTag.vue'
import WorkflowDialog from '@/components/WorkflowDialog.vue'
import { http } from '@/api/http'
import type { PagedResult, PayrollRun } from '@/api/types'
import type { Model } from '@/resources/types'
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, monthName } from '@/utils/format'
import { enumLabel } from '@/resources/options'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { useNotifications } from '@/stores/notifications'
import { P } from '@/utils/permissions'
import { useI18n } from 'vue-i18n'

const { t, te } = useI18n()
const route = useRoute()
const router = useRouter()
const notify = useNotify()
const session = useSession()
const notifications = useNotifications()
const id = String(route.params.id)
const run = ref<PayrollRun | null>(null)
const slips = ref<Model[]>([])
const slipTotal = ref(0)
const page = ref(1)
const search = ref('')
const warningsOnly = ref(false)
const variance = ref<Model[]>([])
const tab = ref('payslips')
const busy = ref(false)
const openWorkflow = ref<string | null>(null)
async function loadRun() { run.value = (await notify.attempt(() => http.get<PayrollRun>(`/payroll/runs/${id}`))) ?? null }
async function loadSlips() {
  const r = await http.get<PagedResult<Model>>(`/payroll/runs/${id}/payslips`, { search: search.value || null, withWarningsOnly: warningsOnly.value || null, page: page.value, pageSize: 50 }).catch(() => null)
  slips.value = r?.items ?? []; slipTotal.value = r?.total ?? 0
}
const loadVariance = async () => (variance.value = await http.get<Model[]>(`/payroll/runs/${id}/variance`, { thresholdPercent: 10 }).catch(() => []))
const returns = ref<{ kind: string; name: string }[]>([])
const loadReturns = async () => (returns.value = await http.get<{ kind: string; name: string }[]>(`/payroll/runs/${id}/returns`).catch(() => []))
const loadAll = () => Promise.all([loadRun(), loadSlips(), loadVariance(), loadReturns()])
let off: (() => void) | undefined
onMounted(() => { loadAll(); off = notifications.onNotification(n => { if (n.link?.includes(id)) loadAll() }) })
onBeforeUnmount(() => off?.())

const STAGES = ['Draft', 'Calculated', 'InReview', 'Approved', 'Locked', 'Published']
const stage = computed(() => Math.max(0, STAGES.indexOf(run.value?.runStatus ?? 'Draft')))
const stageItems = computed(() => STAGES.map(s => ({ label: t(`enums.PayrollRunStatus.${s}`) })))
const st = computed(() => run.value?.runStatus)
const editable = computed(() => st.value === 'Draft' || st.value === 'Calculated')

async function act(path: string, body: Model = {}, msg = 'common.saved', confirmKey?: string) {
  if (confirmKey && !(await notify.ask(confirmKey, { danger: confirmKey.includes('cancel') }))) return
  busy.value = true
  const r = await notify.attempt(() => http.post(`/payroll/runs/${id}/${path}`, { runId: id, ...body }), msg)
  busy.value = false
  if (r !== undefined) loadAll()
}
const calculate = () => act('calculate', { employeeIds: [] }, 'payroll.calculated')
const submitDialog = ref(false)
const notes = ref('')
const reopenDialog = ref(false)
const reason = ref('')
const statement = (s: Model) => notify.attempt(() => http.download(`/payroll/runs/${id}/settlement/${s.employeeId}/pdf`))
async function hold(s: Model) {
  await notify.attempt(() => http.post(`/payroll/runs/${id}/hold/${s.employeeId}`, { hold: !s.isOnHold }))
  loadSlips()
}
const download = (path: string, query?: Record<string, string>) => notify.attempt(() => http.download(`/payroll/runs/${id}/${path}`, { query }))
const exportsMenu = ref<InstanceType<typeof Menu> | null>(null)
const exportItems = computed(() => [
  { label: t('payroll.registerXlsx'), icon: 'pi pi-file-excel', command: () => download('register', { format: 'xlsx' }) },
  { label: t('payroll.registerCsv'), icon: 'pi pi-file', command: () => download('register', { format: 'csv' }) },
  { label: t('payroll.journal'), icon: 'pi pi-book', command: () => download('journal') },
  { separator: true },
  { label: t('payroll.bankFileDefault'), icon: 'pi pi-building-columns', command: () => download('bank-file') },
  ...['Generic', 'WpsSif', 'Neft', 'Bacs', 'Nacha', 'SaudiWps', 'Giro'].map(f => ({ label: t('payroll.bankFileAs', { format: enumLabel('BankFileFormat', f) }), icon: 'pi pi-file', command: () => download('bank-file', { format: f }) })),
  ...(returns.value.length && ['Approved', 'Locked', 'Published'].includes(run.value?.runStatus ?? '')
    ? [{ separator: true }, ...returns.value.map(r => ({ label: t('payroll.returnFile', { name: te(`payroll.returns.${r.kind}`) ? t(`payroll.returns.${r.kind}`) : r.name }), icon: 'pi pi-send', command: () => download(`returns/${r.kind}`) }))]
    : [])
])
const kpis = computed(() => run.value ? [
  ['fields.employees', String(run.value.employeeCount)], ['payroll.gross', fmtMoney(run.value.totalGross, run.value.currency)],
  ['payroll.deductions', fmtMoney(run.value.totalDeductions, run.value.currency)], ['payroll.net', fmtMoney(run.value.totalNet, run.value.currency)],
  ['payroll.employerCost', fmtMoney(run.value.totalEmployerCost, run.value.currency)]
] : [])
let timer: ReturnType<typeof setTimeout> | undefined
const onSearch = () => { clearTimeout(timer); timer = setTimeout(() => { page.value = 1; loadSlips() }, 300) }
</script>

<template>
  <div>
    <Skeleton v-if="!run" height="10rem" />
    <template v-else>
      <PageHeader :title="`${monthName(run.month, run.year)} · ${run.legalEntityName}`" :subtitle="`${$t(`enums.PayrollRunType.${run.runType}`)} · ${fmtDate(run.periodStart)} – ${fmtDate(run.periodEnd)} · ${$t('fields.payDate')}: ${fmtDate(run.payDate)}`" back="/payroll/runs">
        <Button v-if="run.workflowInstanceId" icon="pi pi-sitemap" outlined :aria-label="$t('workflow.trail')" @click="openWorkflow = run.workflowInstanceId" />
        <Button v-if="session.can(P.Payroll.Export) && st !== 'Draft'" :label="$t('common.export')" icon="pi pi-download" outlined @click="e => exportsMenu?.toggle(e)" />
        <Menu ref="exportsMenu" :model="exportItems" popup />
        <template v-if="session.can(P.Payroll.Run)">
          <Button v-if="editable" :label="st === 'Draft' ? $t('payroll.calculate') : $t('payroll.recalculate')" icon="pi pi-calculator" :loading="busy" :outlined="st === 'Calculated'" @click="calculate" />
          <Button v-if="st === 'Calculated'" :label="$t('payroll.submitForApproval')" icon="pi pi-send" @click="notes = ''; submitDialog = true" />
          <Button v-if="['InReview', 'Approved'].includes(st!)" :label="$t('payroll.reopen')" icon="pi pi-replay" outlined @click="reason = ''; reopenDialog = true" />
          <Button v-if="['Draft', 'Calculated'].includes(st!)" icon="pi pi-ban" severity="danger" text :aria-label="$t('common.cancel')" @click="act('cancel', {}, 'payroll.runCancelled', 'payroll.confirmCancelRun')" />
        </template>
        <Button v-if="st === 'Approved' && session.can(P.Payroll.Lock)" :label="$t('payroll.lock')" icon="pi pi-lock" :loading="busy" @click="act('lock', {}, 'payroll.locked', 'payroll.confirmLock')" />
        <Button v-if="st === 'Locked' && session.can(P.Payroll.Publish)" :label="$t('payroll.publish')" icon="pi pi-megaphone" :loading="busy" @click="act('publish', {}, 'payroll.published', 'payroll.confirmPublish')" />
      </PageHeader>
      <div class="hcm-card mb-4"><Steps :model="stageItems" :active-step="stage" :readonly="true" /></div>
      <Message v-if="st === 'Cancelled'" severity="error" :closable="false" class="mb-4">{{ $t('payroll.runIsCancelled') }}</Message>
      <div class="mb-4 grid grid-cols-2 gap-3 md:grid-cols-5">
        <div v-for="[k, v] in kpis" :key="k" class="hcm-card !p-3"><p class="text-xs text-surface-500">{{ $t(k) }}</p><p class="mt-1 text-lg font-semibold">{{ v }}</p></div>
      </div>
      <p v-if="run.calculatedAt" class="mb-2 text-xs text-surface-500">{{ $t('payroll.calculatedAt', { at: fmtDateTime(run.calculatedAt) }) }}<template v-if="run.lockedAt"> · {{ $t('payroll.lockedAt', { at: fmtDateTime(run.lockedAt) }) }}</template><template v-if="run.publishedAt"> · {{ $t('payroll.publishedAt', { at: fmtDateTime(run.publishedAt) }) }}</template></p>

      <Tabs v-model:value="tab">
        <TabList><Tab value="payslips">{{ $t('payroll.payslips') }} ({{ slipTotal }})</Tab><Tab value="variance">{{ $t('payroll.variance') }} ({{ variance.length }})</Tab></TabList>
        <TabPanels class="!px-0">
          <TabPanel value="payslips">
            <div class="mb-3 flex flex-wrap items-center gap-3">
              <InputText v-model="search" :placeholder="$t('common.search')" class="w-64" @input="onSearch" />
              <label class="flex items-center gap-2 text-sm"><ToggleSwitch v-model="warningsOnly" @update:model-value="page = 1; loadSlips()" />{{ $t('payroll.warningsOnly') }}</label>
            </div>
            <div class="hcm-card">
              <DataTable :value="slips" lazy paginator :rows="50" :total-records="slipTotal" :first="(page - 1) * 50" size="small" row-hover class="cursor-pointer"
                @page="e => { page = e.page + 1; loadSlips() }" @row-click="e => router.push(`/payroll/payslips/${e.data.id}`)">
                <template #empty>{{ st === 'Draft' ? $t('payroll.notCalculated') : $t('common.nothingHere') }}</template>
                <Column :header="$t('fields.employee')"><template #body="{ data }"><span class="font-medium">{{ data.employeeName }}</span><span class="block text-xs text-surface-500">{{ data.employeeNumber }}</span></template></Column>
                <Column :header="$t('payroll.paidDays')"><template #body="{ data }">{{ fmtNumber(data.paidDays, 1) }}<span v-if="data.lopDays" class="text-xs text-red-500"> (−{{ fmtNumber(data.lopDays, 1) }})</span></template></Column>
                <Column :header="$t('payroll.overtimeHours')"><template #body="{ data }">{{ data.overtimeHours ? fmtNumber(data.overtimeHours, 1) : '' }}</template></Column>
                <Column :header="$t('payroll.gross')"><template #body="{ data }">{{ fmtMoney(data.grossEarnings, run!.currency) }}</template></Column>
                <Column :header="$t('payroll.deductions')"><template #body="{ data }">{{ fmtMoney(data.totalDeductions, run!.currency) }}</template></Column>
                <Column :header="$t('payroll.net')"><template #body="{ data }"><span class="font-semibold">{{ fmtMoney(data.netPay, run!.currency) }}</span></template></Column>
                <Column><template #body="{ data }"><i v-if="data.warnings" v-tooltip="data.warnings" class="pi pi-exclamation-triangle text-amber-500" /><StatusTag v-if="data.isOnHold" value="OnHold" /></template></Column>
                <Column body-class="text-end"><template #body="{ data }"><Button v-if="run!.runType === 'FinalSettlement'" icon="pi pi-file-pdf" text rounded v-tooltip="$t('payroll.settlementStatement')" @click.stop="statement(data)" /><Button v-if="editable && session.can(P.Payroll.Run)" :icon="data.isOnHold ? 'pi pi-play' : 'pi pi-pause'" text rounded v-tooltip="data.isOnHold ? $t('payroll.release') : $t('payroll.hold')" @click.stop="hold(data)" /></template></Column>
              </DataTable>
            </div>
          </TabPanel>
          <TabPanel value="variance">
            <p class="mb-3 text-sm text-surface-500">{{ $t('payroll.varianceHint') }}</p>
            <div class="hcm-card">
              <DataTable :value="variance" size="small">
                <template #empty>{{ $t('payroll.noVariance') }}</template>
                <Column field="employeeName" :header="$t('fields.employee')" />
                <Column :header="$t('payroll.previousNet')"><template #body="{ data }">{{ fmtMoney(data.previousNet, run!.currency) }}</template></Column>
                <Column :header="$t('payroll.currentNet')"><template #body="{ data }">{{ fmtMoney(data.currentNet, run!.currency) }}</template></Column>
                <Column :header="$t('payroll.difference')"><template #body="{ data }"><span :class="data.difference < 0 ? 'text-red-600' : 'text-green-600'">{{ fmtMoney(data.difference, run!.currency) }} ({{ fmtNumber(data.percentChange, 1) }}%)</span></template></Column>
              </DataTable>
            </div>
          </TabPanel>
        </TabPanels>
      </Tabs>
    </template>
    <WorkflowDialog :instance-id="openWorkflow" @close="openWorkflow = null" @changed="openWorkflow = null; loadRun()" />
    <Dialog v-model:visible="submitDialog" modal :header="$t('payroll.submitForApproval')" :style="{ width: '28rem' }">
      <Textarea v-model="notes" rows="3" class="w-full" :placeholder="$t('fields.notes')" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="submitDialog = false" /><Button :label="$t('common.submit')" @click="submitDialog = false; act('submit', { notes }, 'payroll.submitted')" /></template>
    </Dialog>
    <Dialog v-model:visible="reopenDialog" modal :header="$t('payroll.reopen')" :style="{ width: '28rem' }">
      <Textarea v-model="reason" rows="3" class="w-full" :placeholder="$t('fields.reason')" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="reopenDialog = false" /><Button :label="$t('payroll.reopen')" :disabled="!reason" @click="reopenDialog = false; act('reopen', { reason }, 'payroll.reopened')" /></template>
    </Dialog>
  </div>
</template>
