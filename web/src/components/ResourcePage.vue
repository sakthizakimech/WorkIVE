<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import DataTable, { type DataTablePageEvent } from 'primevue/datatable'
import Column from 'primevue/column'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import IconField from 'primevue/iconfield'
import InputIcon from 'primevue/inputicon'
import Menu from 'primevue/menu'
import PageHeader from './PageHeader.vue'
import EmptyState from './EmptyState.vue'
import CellValue from './CellValue.vue'
import DynamicForm from './DynamicForm.vue'
import FieldInput from './FieldInput.vue'
import { http, ApiError, type Query } from '@/api/http'
import type { Model, ResourceConfig, RowAction } from '@/resources/types'
import { invalidateOptions } from '@/resources/options'
import { useSession } from '@/stores/session'
import { useNotify } from '@/composables/useNotify'
import { exportCsv } from '@/utils/csv'

/**
 * Generic list + create/edit/delete screen driven by a ResourceConfig.
 * Covers the many configuration screens (organization units, leave types, shifts, pay components, groups, webhooks …).
 */
const props = defineProps<{ config: ResourceConfig; embedded?: boolean }>()
const emit = defineEmits<{ loaded: [Model[]] }>()
const { t } = useI18n()
const router = useRouter()
const session = useSession()
const notify = useNotify()

const cfg = computed(() => props.config)
const rowKey = computed(() => cfg.value.rowKey ?? 'id')
const canManage = computed(() => !cfg.value.manage || session.can(...cfg.value.manage))
const rows = ref<Model[]>([])
const total = ref(0)
const loading = ref(false)
const search = ref('')
const filters = reactive<Model>({})
const page = ref(1)
const pageSize = ref(25)

for (const f of cfg.value.filters ?? []) if (f.default !== undefined) filters[f.key] = f.default

function listPath() { const p = cfg.value.list.path; return typeof p === 'function' ? p() : p }
function baseQuery(): Query { const q = cfg.value.list.query; return typeof q === 'function' ? q() : q ?? {} }

async function load() {
  loading.value = true
  try {
    const query: Query = { ...baseQuery(), ...filters }
    if (cfg.value.list.paged) Object.assign(query, { page: page.value, pageSize: pageSize.value, search: search.value || undefined })
    const raw = await http.get<unknown>(listPath(), query)
    const items = cfg.value.list.map ? cfg.value.list.map(raw) : cfg.value.list.paged ? (raw as { items: Model[] }).items : (raw as Model[])
    rows.value = items
    total.value = cfg.value.list.paged ? (raw as { total: number }).total : items.length
    emit('loaded', items)
  } catch (e) {
    notify.error(e)
  } finally {
    loading.value = false
  }
}
onMounted(load)
let searchTimer: ReturnType<typeof setTimeout> | undefined
watch(search, () => { if (cfg.value.list.paged) { clearTimeout(searchTimer); searchTimer = setTimeout(() => { page.value = 1; load() }, 350) } })
watch(filters, () => { page.value = 1; load() }, { deep: true })
watch(() => props.config, () => load())

const visibleRows = computed(() => {
  if (cfg.value.list.paged || !search.value) return rows.value
  const q = search.value.toLowerCase()
  return rows.value.filter(r => JSON.stringify(r).toLowerCase().includes(q))
})

function onPage(e: DataTablePageEvent) { page.value = e.page + 1; pageSize.value = e.rows; load() }

// ---------- create / edit ----------
const dialog = ref(false)
/** Saving with an id updates, so every resource with a form can be edited unless it opts out. */
const canEdit = computed(() => canManage.value && !!cfg.value.form && cfg.value.update !== false)
const editing = ref<Model | null>(null)
const model = ref<Model>({})
const errors = ref<Record<string, string>>({})
const saving = ref(false)

function defaults(): Model {
  const m: Model = {}
  for (const f of cfg.value.form ?? []) m[f.key] = f.default !== undefined ? structuredClone(f.default) : f.type === 'bool' ? false : f.type === 'multiselect' || f.type === 'tags' ? [] : null
  return m
}
function openCreate() { editing.value = null; model.value = defaults(); errors.value = {}; dialog.value = true }
async function openEdit(row: Model) {
  if (!cfg.value.form || cfg.value.update === false) return
  const upd = cfg.value.update ?? {}
  editing.value = row
  errors.value = {}
  const base = upd.fromRow ? await upd.fromRow(row) : row
  model.value = { ...defaults(), ...JSON.parse(JSON.stringify(base)) } // Rows are reactive proxies, which structuredClone refuses.
  dialog.value = true
}

async function save() {
  saving.value = true
  errors.value = {}
  try {
    if (editing.value) {
      const upd = cfg.value.update || {}
      const body = upd.toBody ? upd.toBody(model.value, editing.value) : { ...model.value, id: editing.value[rowKey.value] }
      const path = upd.path ? upd.path(editing.value) : listPath()
      await (upd.method === 'PUT' ? http.put(path, body) : http.post(path, body))
    } else {
      const cr = cfg.value.create || {}
      const body = cr.toBody ? cr.toBody(model.value) : model.value
      const path = typeof cr.path === 'function' ? cr.path(model.value) : cr.path ?? listPath()
      await (cr.method === 'PUT' ? http.put(path, body) : http.post(path, body))
    }
    invalidateOptions(...(cfg.value.invalidates ?? []))
    dialog.value = false
    notify.success('common.saved')
    await load()
  } catch (e) {
    if (e instanceof ApiError && e.errors) errors.value = e.fieldErrors
    notify.error(e)
  } finally {
    saving.value = false
  }
}

async function remove(row: Model) {
  const rm = cfg.value.remove
  if (!rm || !(await notify.ask('common.confirmDelete', { danger: true }))) return
  const ok = await notify.attempt(() => http.delete(rm.path(row)), 'common.deleted')
  if (ok !== undefined) { invalidateOptions(...(cfg.value.invalidates ?? [])); await load() }
}

// ---------- row actions ----------
const ctx = { reload: load, openEdit, toast: (s: string, sev: 'success' | 'info' | 'warn' | 'error' = 'success') => notify.toast.add({ severity: sev, summary: s, life: 4000 }) }
const promptAction = ref<{ action: RowAction; row: Model } | null>(null)
const promptModel = ref<Model>({})

async function runAction(action: RowAction, row: Model) {
  if (action.prompt?.length) { promptModel.value = {}; promptAction.value = { action, row }; return }
  if (action.confirm && !(await notify.ask(action.confirm, { danger: action.severity === 'danger' }))) return
  await execute(action, row, {})
}
async function execute(action: RowAction, row: Model, input: Model) {
  const r = await notify.attempt(() => action.run(row, input, ctx))
  if (r !== undefined) { promptAction.value = null; await load() }
}

const actionMenu = ref<InstanceType<typeof Menu> | null>(null)
const menuItems = ref<{ label: string; icon: string; command: () => void }[]>([])
function rowActions(row: Model) {
  return (cfg.value.rowActions ?? []).filter(a => (!a.permission || session.can(a.permission)) && (!a.visible || a.visible(row)))
}
function openMenu(event: Event, row: Model) {
  menuItems.value = rowActions(row).map(a => ({ label: t(a.label), icon: a.icon, command: () => runAction(a, row) }))
  actionMenu.value?.toggle(event)
}
const hasActions = computed(() => canEdit.value || canManage.value && !!cfg.value.remove || (cfg.value.rowActions?.length ?? 0) > 0)

function onRowClick(e: { data: Model; originalEvent: Event }) {
  if ((e.originalEvent.target as HTMLElement).closest('button')) return
  if (cfg.value.rowLink) router.push(cfg.value.rowLink(e.data))
  else if (canEdit.value) openEdit(e.data)
}

function doExport() {
  exportCsv(`${t(cfg.value.title)}.csv`, cfg.value.columns.map(c => ({ key: c.key, label: c.label ? t(c.label) : t(`fields.${c.key}`), type: c.type })), visibleRows.value)
}

defineExpose({ reload: load, openCreate, rows })
</script>

<template>
  <div>
    <PageHeader v-if="!embedded" :title="$t(cfg.title)" :subtitle="cfg.subtitle ? $t(cfg.subtitle) : undefined" :icon="cfg.icon">
      <slot name="actions" />
      <Button v-if="cfg.create !== false && cfg.form && canManage" :label="cfg.create && cfg.create.label ? $t(cfg.create.label) : $t('common.new')" icon="pi pi-plus" @click="openCreate" />
    </PageHeader>

    <div class="rounded-xl border border-surface-200 bg-surface-0 dark:border-surface-800 dark:bg-surface-900">
      <div class="flex flex-wrap items-center gap-2 border-b border-surface-200 p-3 dark:border-surface-800">
        <IconField v-if="cfg.searchable !== false" class="w-full sm:w-64">
          <InputIcon class="pi pi-search" />
          <InputText v-model="search" :placeholder="$t('common.search')" fluid size="small" />
        </IconField>
        <div v-for="f in cfg.filters ?? []" :key="f.key" class="w-full sm:w-52">
          <FieldInput v-model="filters[f.key]" :field="{ ...f, placeholder: f.placeholder ?? $t(f.label ?? `fields.${f.key}`) }" :model="filters" />
        </div>
        <div class="ms-auto flex items-center gap-1">
          <slot name="toolbar" />
          <Button v-if="embedded && cfg.create !== false && cfg.form && canManage" :label="$t('common.new')" icon="pi pi-plus" size="small" @click="openCreate" />
          <Button v-tooltip.bottom="$t('common.export')" icon="pi pi-download" text rounded severity="secondary" :aria-label="$t('common.export')" @click="doExport" />
          <Button v-tooltip.bottom="$t('common.refresh')" icon="pi pi-refresh" text rounded severity="secondary" :loading="loading" :aria-label="$t('common.refresh')" @click="load" />
        </div>
      </div>

      <DataTable :value="visibleRows" :data-key="rowKey" :loading="loading" :lazy="cfg.list.paged" :paginator="cfg.list.paged ? total > pageSize : visibleRows.length > 25"
        :rows="pageSize" :total-records="total" :first="(page - 1) * pageSize" :rows-per-page-options="[10, 25, 50, 100]" removable-sort
        :row-hover="true" :class="(cfg.rowLink || canEdit) ? 'cursor-pointer' : ''" scrollable size="small" @page="onPage" @row-click="onRowClick">
        <template #empty><EmptyState :icon="cfg.emptyIcon" /></template>
        <Column v-for="c in cfg.columns" :key="c.key" :field="c.key" :header="c.label ? $t(c.label) : $t(`fields.${c.key}`)" :sortable="!cfg.list.paged && c.sortable !== false" :style="c.width ? { width: c.width } : undefined">
          <template #body="{ data }"><CellValue :column="c" :row="data" /></template>
        </Column>
        <Column v-if="hasActions" :header="''" style="width: 1%" body-class="text-end whitespace-nowrap">
          <template #body="{ data }">
            <Button v-if="canEdit" icon="pi pi-pencil" text rounded size="small" severity="secondary" :aria-label="$t('common.edit')" @click.stop="openEdit(data)" />
            <Button v-if="canManage && cfg.remove && (!cfg.remove.visible || cfg.remove.visible(data))" icon="pi pi-trash" text rounded size="small" severity="danger" :aria-label="$t('common.delete')" @click.stop="remove(data)" />
            <Button v-if="rowActions(data).length" icon="pi pi-ellipsis-v" text rounded size="small" severity="secondary" :aria-label="$t('common.more')" @click.stop="openMenu($event, data)" />
          </template>
        </Column>
      </DataTable>
    </div>
    <Menu ref="actionMenu" :model="menuItems" popup />

    <Dialog v-model:visible="dialog" modal :header="editing ? $t('common.edit') + ' — ' + $t(cfg.title) : $t('common.new') + ' — ' + $t(cfg.title)"
      :style="{ width: cfg.formWidth ?? '44rem' }" :breakpoints="{ '768px': '96vw' }" :draggable="false">
      <form id="resource-form" @submit.prevent="save">
        <DynamicForm :fields="cfg.form ?? []" :model="model" :errors="errors" :is-edit="!!editing" />
      </form>
      <template #footer>
        <Button :label="$t('common.cancel')" severity="secondary" text @click="dialog = false" />
        <Button type="submit" form="resource-form" :label="$t('common.save')" icon="pi pi-check" :loading="saving" />
      </template>
    </Dialog>

    <Dialog :visible="!!promptAction" modal :header="promptAction ? $t(promptAction.action.label) : ''" :style="{ width: '32rem' }" :breakpoints="{ '640px': '96vw' }" @update:visible="v => !v && (promptAction = null)">
      <DynamicForm v-if="promptAction" :fields="promptAction.action.prompt ?? []" :model="promptModel" />
      <template #footer>
        <Button :label="$t('common.cancel')" severity="secondary" text @click="promptAction = null" />
        <Button :label="$t('common.confirm')" :severity="promptAction?.action.severity === 'danger' ? 'danger' : undefined" @click="promptAction && execute(promptAction.action, promptAction.row, promptModel)" />
      </template>
    </Dialog>
  </div>
</template>
