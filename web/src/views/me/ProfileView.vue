<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import QRCode from 'qrcode'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import Button from 'primevue/button'
import Password from 'primevue/password'
import InputOtp from 'primevue/inputotp'
import Avatar from 'primevue/avatar'
import Message from 'primevue/message'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Tag from 'primevue/tag'
import Dialog from 'primevue/dialog'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import StatusTag from '@/components/StatusTag.vue'
import FieldInput from '@/components/FieldInput.vue'
import { http } from '@/api/http'
import { useSession } from '@/stores/session'
import { useNotify } from '@/composables/useNotify'
import { personalBody, personalFields, personalModel } from '@/resources/employeeForms'
import type { Model } from '@/resources/types'
import { fmtDate, fmtDateTime, initials } from '@/utils/format'
import { P } from '@/utils/permissions'
import { subscribePush } from '@/pwa'

const session = useSession()
const notify = useNotify()
const route = useRoute()
const tab = ref((route.query.tab as string) ?? 'profile')
const employee = ref<Model | null>(null)
const editing = ref(false)
const form = ref<Model>({})
const errors = ref<Record<string, string>>({})
const saving = ref(false)

async function loadEmployee() {
  if (!session.me?.employeeId) return
  employee.value = await http.get<Model>(`/employees/${session.me.employeeId}`)
}
onMounted(() => { loadEmployee().catch(notify.error); loadSecurity() })

function startEdit() { form.value = personalModel(employee.value!); errors.value = {}; editing.value = true }
async function savePersonal() {
  saving.value = true
  const r = await notify.attempt(() => http.put<{ applied: boolean; changeRequestId: string | null }>(`/employees/${employee.value!.id}/personal`, personalBody(employee.value!.id, form.value, employee.value!.customFieldsJson)))
  saving.value = false
  if (!r) return
  editing.value = false
  if (r.applied) { notify.success('common.saved'); await loadEmployee() } else notify.info('profile.changeSubmitted')
}

// ---- Security ----
const pw = ref({ currentPassword: '', newPassword: '', confirm: '' })
async function changePassword() {
  if (pw.value.newPassword !== pw.value.confirm) return notify.error(new Error('auth.passwordsDiffer'))
  const ok = await notify.attempt(() => http.post('/auth/change-password', { currentPassword: pw.value.currentPassword, newPassword: pw.value.newPassword }), 'auth.passwordChanged')
  if (ok !== undefined) { pw.value = { currentPassword: '', newPassword: '', confirm: '' }; session.mustChangePassword = false }
}
const mfaEnabled = ref<boolean | null>(null)
const mfaSetup = ref<{ secret: string; qr: string } | null>(null)
const mfaCode = ref('')
const recoveryCodes = ref<string[] | null>(null)
const disablePassword = ref('')
const history = ref<Model[]>([])
async function loadSecurity() {
  try { history.value = await http.get<Model[]>('/me/login-history') } catch { history.value = [] }
  try { const u = await http.get<{ user: { mfaEnabled: boolean } }>(`/security/users/${session.me!.userId}`); mfaEnabled.value = u.user.mfaEnabled } catch { mfaEnabled.value = null }
  loadDelegations()
}
async function beginMfa() {
  const s = await notify.attempt(() => http.post<{ secret: string; otpAuthUri: string }>('/auth/mfa/setup'))
  if (s) mfaSetup.value = { secret: s.secret, qr: await QRCode.toDataURL(s.otpAuthUri, { margin: 1, width: 200 }) }
}
async function enableMfa() {
  const codes = await notify.attempt(() => http.post<string[]>('/auth/mfa/enable', { code: mfaCode.value }), 'profile.mfaEnabled')
  if (codes) { recoveryCodes.value = codes; mfaSetup.value = null; mfaCode.value = ''; mfaEnabled.value = true }
}
async function disableMfa() {
  const ok = await notify.attempt(() => http.post('/auth/mfa/disable', { password: disablePassword.value }), 'profile.mfaDisabled')
  if (ok !== undefined) { mfaEnabled.value = false; disablePassword.value = '' }
}
async function enablePush() {
  const { publicKey } = await http.get<{ publicKey: string | null }>('/public/push-key')
  if (!publicKey) return notify.info('profile.pushUnavailable')
  const sub = await subscribePush(publicKey)
  if (!sub) return notify.info('profile.pushDenied')
  await notify.attempt(() => http.post('/notifications/push-subscriptions', { endpoint: sub.endpoint, p256dh: sub.keys?.p256dh, auth: sub.keys?.auth, userAgent: navigator.userAgent }), 'profile.pushEnabled')
}

// ---- Delegations ----
const delegations = ref<Model[]>([])
const delegationDialog = ref(false)
const delegation = ref<Model>({})
async function loadDelegations() { try { delegations.value = await http.get<Model[]>('/me/delegations') } catch { delegations.value = [] } }
async function saveDelegation() {
  const ok = await notify.attempt(() => http.post('/me/delegations', { ...delegation.value, subjectTypes: delegation.value.subjectTypes?.length ? delegation.value.subjectTypes : null }), 'common.saved')
  if (ok !== undefined) { delegationDialog.value = false; loadDelegations() }
}
async function revokeDelegation(id: string) {
  if (await notify.ask('profile.confirmRevoke')) { await notify.attempt(() => http.delete(`/me/delegations/${id}`), 'common.deleted'); loadDelegations() }
}
const subjectTypes = ['LeaveRequest', 'AttendanceRegularization', 'EmployeeChange', 'AssetRequest', 'LetterRequest', 'ServiceRequest', 'OvertimeRequest', 'Loan', 'PayrollRun'].map(v => ({ value: v, label: v.replace(/([a-z])([A-Z])/g, '$1 $2') }))

const facts = computed(() => {
  const e = employee.value
  if (!e) return []
  return [
    ['fields.employeeNumber', e.employeeNumber], ['fields.jobTitle', e.jobTitle], ['fields.departmentName', e.departmentName], ['fields.managerName', e.managerName],
    ['fields.legalEntityName', e.legalEntityName], ['fields.branchName', e.branchName], ['fields.gradeName', e.gradeName], ['fields.hireDate', fmtDate(e.hireDate)],
    ['fields.workEmail', e.workEmail], ['fields.mobilePhone', e.mobilePhone], ['fields.yearsOfService', e.yearsOfService?.toFixed(1)]
  ].filter(([, v]) => v)
})
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.myProfile')" />
    <Tabs v-model:value="tab">
      <TabList>
        <Tab value="profile">{{ $t('profile.profile') }}</Tab>
        <Tab value="security">{{ $t('profile.security') }}</Tab>
        <Tab value="delegations">{{ $t('profile.delegations') }}</Tab>
      </TabList>
      <TabPanels class="!px-0">
        <TabPanel value="profile">
          <div v-if="!session.me?.employeeId" class="hcm-card">
            <p class="font-medium">{{ session.me?.displayName }}</p><p class="text-sm text-surface-500" dir="ltr">{{ session.me?.email }}</p>
          </div>
          <div v-else-if="employee" class="grid gap-4 lg:grid-cols-3">
            <div class="hcm-card flex flex-col items-center text-center">
              <Avatar :label="initials(employee.displayName)" :image="employee.photoUrl ?? undefined" shape="circle" size="xlarge" class="!h-24 !w-24 !bg-primary-100 !text-2xl !text-primary-700" />
              <h2 class="mt-3 text-lg font-semibold">{{ employee.displayName }}</h2>
              <p v-if="employee.name?.nativeFullName" class="text-surface-500" dir="rtl">{{ employee.name.nativeFullName }}</p>
              <p class="text-sm text-surface-500">{{ employee.jobTitle }}</p>
              <StatusTag :value="employee.status" enum-name="EmploymentStatus" class="mt-2" />
              <dl class="mt-4 w-full space-y-2 text-start text-sm">
                <div v-for="[k, v] in facts" :key="k" class="flex justify-between gap-3 border-b border-surface-100 pb-1 dark:border-surface-800">
                  <dt class="text-surface-500">{{ $t(k as string) }}</dt><dd class="truncate font-medium">{{ v }}</dd>
                </div>
              </dl>
            </div>
            <div class="hcm-card lg:col-span-2">
              <div class="mb-4 flex items-center justify-between">
                <h3 class="font-semibold">{{ $t('profile.personal') }}</h3>
                <Button v-if="!editing && session.can(P.Ess.ProfileEdit, P.Employees.Edit)" :label="$t('common.edit')" icon="pi pi-pencil" size="small" outlined @click="startEdit" />
              </div>
              <template v-if="editing">
                <Message severity="info" :closable="false" class="mb-4">{{ $t('profile.approvalNote') }}</Message>
                <DynamicForm :fields="personalFields" :model="form" :errors="errors" />
                <div class="mt-4 flex justify-end gap-2">
                  <Button :label="$t('common.cancel')" text severity="secondary" @click="editing = false" />
                  <Button :label="$t('common.submit')" icon="pi pi-check" :loading="saving" @click="savePersonal" />
                </div>
              </template>
              <dl v-else class="grid gap-x-6 gap-y-3 text-sm sm:grid-cols-2">
                <div v-for="f in personalFields" :key="f.key">
                  <dt class="text-surface-500">{{ $t(f.label ?? `fields.${f.key}`) }}</dt>
                  <dd class="font-medium">{{ (personalModel(employee) as Model)[f.key] || '—' }}</dd>
                </div>
              </dl>
            </div>
            <div class="hcm-card lg:col-span-3">
              <h3 class="mb-3 font-semibold">{{ $t('profile.dependents') }}</h3>
              <DataTable :value="employee.dependents" size="small">
                <template #empty>{{ $t('common.nothingHere') }}</template>
                <Column field="name" :header="$t('fields.name')" />
                <Column field="relation" :header="$t('fields.relation')" />
                <Column :header="$t('fields.dateOfBirth')"><template #body="{ data }">{{ fmtDate(data.dateOfBirth) }}</template></Column>
                <Column :header="$t('fields.isInsured')"><template #body="{ data }"><i :class="data.isInsured ? 'pi pi-check text-green-500' : 'pi pi-minus text-surface-300'" /></template></Column>
              </DataTable>
            </div>
          </div>
        </TabPanel>

        <TabPanel value="security">
          <div class="grid gap-4 lg:grid-cols-2">
            <form class="hcm-card space-y-3" @submit.prevent="changePassword">
              <h3 class="font-semibold">{{ $t('auth.changePassword') }}</h3>
              <Password v-model="pw.currentPassword" :placeholder="$t('auth.currentPassword')" :feedback="false" toggle-mask fluid autocomplete="current-password" />
              <Password v-model="pw.newPassword" :placeholder="$t('auth.newPassword')" toggle-mask fluid autocomplete="new-password" />
              <Password v-model="pw.confirm" :placeholder="$t('auth.confirmPassword')" :feedback="false" toggle-mask fluid autocomplete="new-password" />
              <Button type="submit" :label="$t('auth.changePassword')" :disabled="!pw.currentPassword || !pw.newPassword" />
            </form>
            <div class="hcm-card space-y-3">
              <div class="flex items-center justify-between">
                <h3 class="font-semibold">{{ $t('profile.mfa') }}</h3>
                <Tag v-if="mfaEnabled !== null" :value="mfaEnabled ? $t('common.enabled') : $t('common.disabled')" :severity="mfaEnabled ? 'success' : 'secondary'" />
              </div>
              <p class="text-sm text-surface-500">{{ $t('profile.mfaHint') }}</p>
              <template v-if="mfaEnabled">
                <Password v-model="disablePassword" :placeholder="$t('fields.password')" :feedback="false" toggle-mask fluid />
                <Button :label="$t('profile.disableMfa')" severity="danger" outlined :disabled="!disablePassword" @click="disableMfa" />
              </template>
              <template v-else-if="mfaSetup">
                <div class="flex flex-col items-center gap-2">
                  <img :src="mfaSetup.qr" alt="QR" class="rounded border border-surface-200 bg-white p-1" />
                  <code class="select-all break-all text-xs" dir="ltr">{{ mfaSetup.secret }}</code>
                  <InputOtp v-model="mfaCode" :length="6" integer-only dir="ltr" />
                </div>
                <Button :label="$t('profile.enableMfa')" :disabled="mfaCode.length !== 6" @click="enableMfa" />
              </template>
              <Button v-else :label="$t('profile.setupMfa')" icon="pi pi-shield" @click="beginMfa" />
              <hr class="border-surface-200 dark:border-surface-700" />
              <div class="flex items-center justify-between gap-3">
                <span class="text-sm">{{ $t('profile.pushNotifications') }}</span>
                <Button :label="$t('profile.enablePush')" icon="pi pi-bell" size="small" outlined @click="enablePush" />
              </div>
            </div>
            <div class="hcm-card lg:col-span-2">
              <h3 class="mb-3 font-semibold">{{ $t('profile.loginHistory') }}</h3>
              <DataTable :value="history" size="small" paginator :rows="10">
                <Column :header="$t('fields.at')"><template #body="{ data }">{{ fmtDateTime(data.at) }}</template></Column>
                <Column field="method" :header="$t('fields.method')" />
                <Column field="ipAddress" :header="$t('fields.ipAddress')" />
                <Column :header="$t('fields.result')"><template #body="{ data }"><Tag :value="data.succeeded ? $t('common.success') : data.failureReason ?? $t('common.failed')" :severity="data.succeeded ? 'success' : 'danger'" /></template></Column>
                <Column field="userAgent" :header="$t('fields.device')" body-class="max-w-xs truncate" />
              </DataTable>
            </div>
          </div>
        </TabPanel>

        <TabPanel value="delegations">
          <div class="hcm-card">
            <div class="mb-3 flex items-center justify-between">
              <p class="text-sm text-surface-500">{{ $t('profile.delegationHint') }}</p>
              <Button :label="$t('profile.newDelegation')" icon="pi pi-plus" size="small" @click="delegation = { startsAt: new Date().toISOString(), subjectTypes: [] }; delegationDialog = true" />
            </div>
            <DataTable :value="delegations" size="small">
              <template #empty>{{ $t('common.nothingHere') }}</template>
              <Column field="toUserName" :header="$t('fields.delegate')" />
              <Column :header="$t('fields.startsAt')"><template #body="{ data }">{{ fmtDateTime(data.startsAt) }}</template></Column>
              <Column :header="$t('fields.endsAt')"><template #body="{ data }">{{ fmtDateTime(data.endsAt) }}</template></Column>
              <Column :header="$t('fields.subjectTypes')"><template #body="{ data }">{{ data.subjectTypes.length ? data.subjectTypes.join(', ') : $t('common.all') }}</template></Column>
              <Column :header="$t('fields.isActive')"><template #body="{ data }"><Tag :value="data.isActive ? $t('common.active') : $t('common.inactive')" :severity="data.isActive ? 'success' : 'secondary'" /></template></Column>
              <Column style="width: 1%"><template #body="{ data }"><Button icon="pi pi-trash" text rounded severity="danger" size="small" :aria-label="$t('common.delete')" @click="revokeDelegation(data.id)" /></template></Column>
            </DataTable>
          </div>
          <Dialog v-model:visible="delegationDialog" modal :header="$t('profile.newDelegation')" :style="{ width: '34rem' }" :breakpoints="{ '640px': '96vw' }">
            <div class="space-y-3">
              <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.delegate') }}</label><FieldInput v-model="delegation.toUserId" :field="{ key: 'toUserId', type: 'user' }" /></div>
              <div class="grid grid-cols-2 gap-3">
                <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.startsAt') }}</label><FieldInput v-model="delegation.startsAt" :field="{ key: 'startsAt', type: 'datetime' }" /></div>
                <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.endsAt') }}</label><FieldInput v-model="delegation.endsAt" :field="{ key: 'endsAt', type: 'datetime' }" /></div>
              </div>
              <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.subjectTypes') }}</label><FieldInput v-model="delegation.subjectTypes" :field="{ key: 'subjectTypes', type: 'multiselect', options: subjectTypes }" /></div>
              <div><label class="mb-1 block text-sm font-medium">{{ $t('fields.reason') }}</label><FieldInput v-model="delegation.reason" :field="{ key: 'reason', type: 'textarea' }" /></div>
            </div>
            <template #footer>
              <Button :label="$t('common.cancel')" text severity="secondary" @click="delegationDialog = false" />
              <Button :label="$t('common.save')" :disabled="!delegation.toUserId || !delegation.endsAt" @click="saveDelegation" />
            </template>
          </Dialog>
        </TabPanel>
      </TabPanels>
    </Tabs>

    <Dialog :visible="!!recoveryCodes" modal :header="$t('profile.recoveryCodes')" :closable="false" :style="{ width: '28rem' }">
      <p class="mb-3 text-sm text-surface-500">{{ $t('profile.recoveryHint') }}</p>
      <div class="grid grid-cols-2 gap-2 rounded-lg bg-surface-100 p-3 font-mono text-sm dark:bg-surface-800" dir="ltr"><span v-for="c in recoveryCodes" :key="c">{{ c }}</span></div>
      <template #footer><Button :label="$t('common.done')" @click="recoveryCodes = null" /></template>
    </Dialog>
  </div>
</template>
