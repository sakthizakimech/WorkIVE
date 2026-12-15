<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import SelectButton from 'primevue/selectbutton'
import Menu from 'primevue/menu'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { PagedResult } from '@/api/types'
import type { FieldDef, Model } from '@/resources/types'
import { fmtDateTime } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { P } from '@/utils/permissions'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
const notify = useNotify()
const session = useSession()
const rows = ref<Model[]>([])
const total = ref(0)
const page = ref(1)
const search = ref('')
const active = ref<boolean | null>(null)
const activeOptions = [{ label: t('common.all'), value: null }, { label: t('common.active'), value: true }, { label: t('common.inactive'), value: false }]
async function load() {
  const r = await notify.attempt(() => http.get<PagedResult<Model>>('/security/users', { search: search.value || null, active: active.value, page: page.value, pageSize: 25 }))
  if (r) { rows.value = r.items; total.value = r.total }
}
onMounted(load)
const canManage = session.can(P.Security.UsersManage)
const editor = ref<{ model: Model; isNew: boolean } | null>(null)
const createFields: FieldDef[] = [
  { key: 'email', type: 'email', required: true }, { key: 'displayName', required: true }, { key: 'employeeId', type: 'employee' }, { key: 'phone' },
  { key: 'culture', type: 'select', options: 'languages' }, { key: 'groupIds', type: 'multiselect', options: 'userGroups', span: 2 },
  { key: 'password', type: 'password', hint: 'hints.blankPassword' }, { key: 'isTenantAdmin', type: 'bool' }
]
const editFields: FieldDef[] = [{ key: 'displayName', required: true }, { key: 'phone' }, { key: 'culture', type: 'select', options: 'languages' }, { key: 'timeZone', type: 'select', options: 'timeZones' }, { key: 'employeeId', type: 'employee', span: 2 }]
const secret = ref<{ title: string; value: string } | null>(null)
async function open(row?: Model) {
  if (!row) { editor.value = { isNew: true, model: { culture: 'en', isTenantAdmin: false, groupIds: [] } }; return }
  const d = await notify.attempt(() => http.get<Model>(`/security/users/${row.userId}`))
  if (d) editor.value = { isNew: false, model: { userId: row.userId, displayName: d.user.displayName, culture: d.user.culture, employeeId: d.user.employeeId, groups: d.groups, phone: null, timeZone: null } }
}
async function save() {
  const e = editor.value!
  if (e.isNew) {
    const r = await notify.attempt(() => http.post<{ userId: string; temporaryPassword: string | null }>('/security/users', { ...e.model, password: e.model.password || null }), 'admin.userCreated')
    if (!r) return
    if (r.temporaryPassword) secret.value = { title: t('employees.tempPassword'), value: r.temporaryPassword }
  } else if ((await notify.attempt(() => http.put(`/security/users/${e.model.userId}`, e.model), 'common.saved')) === undefined) return
  editor.value = null; load()
}
const menu = ref<InstanceType<typeof Menu> | null>(null)
const menuRow = ref<Model | null>(null)
const ACTIONS: { action: string; icon: string; when: (u: Model) => boolean; danger?: boolean }[] = [
  { action: 'ResetPassword', icon: 'pi pi-key', when: () => true }, { action: 'Unlock', icon: 'pi pi-lock-open', when: u => u.isLockedOut },
  { action: 'ResetMfa', icon: 'pi pi-mobile', when: u => u.mfaEnabled }, { action: 'RevokeSessions', icon: 'pi pi-sign-out', when: () => true },
  { action: 'GrantAdmin', icon: 'pi pi-star', when: u => !u.isTenantAdmin }, { action: 'RevokeAdmin', icon: 'pi pi-star-fill', when: u => u.isTenantAdmin, danger: true },
  { action: 'Activate', icon: 'pi pi-check', when: u => !u.isActive }, { action: 'Deactivate', icon: 'pi pi-ban', when: u => u.isActive, danger: true }
]
const menuItems = ref<Model[]>([])
function openMenu(ev: Event, u: Model) {
  menuRow.value = u
  menuItems.value = [
    ...ACTIONS.filter(a => a.when(u)).map(a => ({ label: t(`enums.UserAdminAction.${a.action}`), icon: a.icon, class: a.danger ? 'text-red-600' : '', command: () => act(u, a.action, a.danger) })),
    { separator: true }, { label: t('common.delete'), icon: 'pi pi-trash', class: 'text-red-600', command: () => remove(u) }
  ]
  menu.value?.toggle(ev)
}
async function act(u: Model, action: string, danger?: boolean) {
  if (!(await notify.ask(t('admin.confirmUserAction', { action: t(`enums.UserAdminAction.${action}`), user: u.displayName }), { danger }))) return
  const r = await notify.attempt(() => http.post<string>(`/security/users/${u.userId}/actions/${action}`), 'common.done')
  if (r === undefined) return
  if (action === 'ResetPassword' && r) secret.value = { title: t('employees.tempPassword'), value: r }
  load()
}
async function remove(u: Model) {
  if (!(await notify.ask('admin.confirmDeleteUser', { danger: true }))) return
  if ((await notify.attempt(() => http.delete(`/security/users/${u.userId}`), 'common.deleted')) !== undefined) load()
}
const copy = (s: string) => navigator.clipboard.writeText(s).then(() => notify.success('common.copied'))
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.users')" :subtitle="$t('admin.userCount', { count: total })">
      <InputText v-model="search" :placeholder="$t('common.search')" class="w-56" @keyup.enter="page = 1; load()" />
      <SelectButton v-model="active" :options="activeOptions" option-label="label" option-value="value" @update:model-value="page = 1; load()" />
      <Button v-if="canManage" :label="$t('admin.newUser')" icon="pi pi-user-plus" @click="open()" />
    </PageHeader>
    <div class="hcm-card">
      <DataTable :value="rows" lazy paginator :rows="25" :total-records="total" :first="(page - 1) * 25" size="small" @page="e => { page = e.page + 1; load() }">
        <template #empty>{{ $t('common.nothingHere') }}</template>
        <Column :header="$t('fields.user')"><template #body="{ data }"><span class="font-medium">{{ data.displayName }}</span><span class="block text-xs text-surface-500">{{ data.email }}</span></template></Column>
        <Column :header="$t('fields.status')">
          <template #body="{ data }"><span class="flex flex-wrap gap-1">
            <Tag :value="data.isActive ? $t('common.active') : $t('common.inactive')" :severity="data.isActive ? 'success' : 'secondary'" />
            <Tag v-if="data.isTenantAdmin" :value="$t('admin.admin')" severity="warn" /><Tag v-if="data.isLockedOut" :value="$t('admin.locked')" severity="danger" />
            <Tag v-if="data.mfaEnabled" value="MFA" severity="info" /></span></template>
        </Column>
        <Column :header="$t('admin.linkedEmployee')"><template #body="{ data }"><RouterLink v-if="data.employeeId" :to="`/employees/${data.employeeId}`" class="text-primary-600"><i class="pi pi-id-card" /></RouterLink></template></Column>
        <Column :header="$t('admin.lastLogin')"><template #body="{ data }">{{ fmtDateTime(data.lastLoginAt) || '—' }}</template></Column>
        <Column field="culture" :header="$t('fields.culture')" />
        <Column v-if="canManage" body-class="text-end whitespace-nowrap">
          <template #body="{ data }"><Button icon="pi pi-pencil" text rounded :aria-label="$t('common.edit')" @click="open(data)" /><Button icon="pi pi-ellipsis-v" text rounded :aria-label="$t('common.actions')" @click="ev => openMenu(ev, data)" /></template>
        </Column>
      </DataTable>
      <Menu ref="menu" :model="menuItems" popup />
    </div>
    <Dialog :visible="!!editor" modal :header="editor?.isNew ? $t('admin.newUser') : $t('admin.editUser')" :style="{ width: '40rem' }" :breakpoints="{ '768px': '96vw' }" @update:visible="v => !v && (editor = null)">
      <template v-if="editor">
        <DynamicForm :fields="editor.isNew ? createFields : editFields" :model="editor.model" />
        <div v-if="!editor.isNew && editor.model.groups?.length" class="mt-4"><p class="hcm-label">{{ $t('nav.groups') }}</p>
          <div class="flex flex-wrap gap-2"><RouterLink v-for="g in editor.model.groups" :key="g.groupId" :to="`/admin/groups/${g.groupId}`"><Tag :value="`${g.groupName} · ${$t(`enums.DataScope.${g.scope}`)}`" /></RouterLink></div></div>
      </template>
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="editor = null" /><Button :label="$t('common.save')" :disabled="editor?.isNew ? !editor.model.email || !editor.model.displayName : !editor?.model.displayName" @click="save" /></template>
    </Dialog>
    <Dialog :visible="!!secret" modal :header="secret?.title" :style="{ width: '26rem' }" @update:visible="v => !v && (secret = null)">
      <Message severity="warn" :closable="false">{{ $t('admin.showOnce') }}</Message>
      <p class="mt-3 flex items-center justify-between rounded bg-surface-100 p-3 font-mono dark:bg-surface-800" dir="ltr">{{ secret?.value }}<Button icon="pi pi-copy" text rounded :aria-label="$t('common.copy')" @click="copy(secret!.value)" /></p>
    </Dialog>
  </div>
</template>
