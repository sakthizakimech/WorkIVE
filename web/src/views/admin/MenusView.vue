<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Tag from 'primevue/tag'
import ToggleSwitch from 'primevue/toggleswitch'
import PageHeader from '@/components/PageHeader.vue'
import DynamicForm from '@/components/DynamicForm.vue'
import { http } from '@/api/http'
import type { FieldDef, Model } from '@/resources/types'
import { loc } from '@/utils/format'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'

interface Item { id: string; key: string; parentKey: string | null; label: Record<string, string>; icon: string; accentColor: string | null; route: string | null; order: number; requiredPermission: string | null; requiredModule: string | null; countryCodes: string[]; isVisible: boolean; showInMobileTabBar: boolean; isGroup: boolean; isOverridden: boolean; isCustom: boolean }
const notify = useNotify()
const session = useSession()
const items = ref<Item[]>([])
const dirtyOrder = ref(false)
const load = async () => { items.value = (await notify.attempt(() => http.get<Item[]>('/config/menu'))) ?? []; dirtyOrder.value = false }
onMounted(load)
const groups = computed(() => items.value.filter(i => !i.parentKey).sort((a, b) => a.order - b.order))
const childrenOf = (key: string) => items.value.filter(i => i.parentKey === key).sort((a, b) => a.order - b.order)
function move(list: Item[], i: number, dir: number) {
  const j = i + dir
  if (j < 0 || j >= list.length) return
  const a = list[i].order; list[i].order = list[j].order; list[j].order = a
  if (list[i].order === list[j].order) list[i].order += dir
  dirtyOrder.value = true
}
async function saveOrder() {
  const ok = await notify.attempt(() => http.put('/config/menu', { items: items.value.map(i => ({ key: i.key, parentKey: i.parentKey, order: i.order })) }), 'common.saved')
  if (ok !== undefined) { await load(); session.loadMe() }
}
const editor = ref<Model | null>(null)
const fields: FieldDef[] = [
  { key: 'key', required: true, disabledWhen: (_, isEdit) => isEdit }, { key: 'parentKey', type: 'select', options: async () => groups.value.map(g => ({ value: g.key, label: loc(g.label) })) },
  { key: 'label', type: 'localized', required: true }, { key: 'icon', placeholder: 'pi pi-star' }, { key: 'accentColor', type: 'color' }, { key: 'route', placeholder: '/reports/…' },
  { key: 'order', type: 'number' }, { key: 'requiredPermission', type: 'select', options: 'permissions' }, { key: 'requiredModule', type: 'select', options: 'modules' },
  { key: 'countryCodes', type: 'multiselect', options: 'countries' }, { key: 'isGroup', type: 'bool' }, { key: 'isVisible', type: 'bool' }, { key: 'showInMobileTabBar', type: 'bool' }
]
const edit = (i?: Item) => (editor.value = i ? { ...i, label: { ...i.label }, _edit: true } : { isVisible: true, isGroup: false, showInMobileTabBar: false, order: 100, countryCodes: [], icon: 'pi pi-link' })
async function save() {
  const m = editor.value!
  if ((await notify.attempt(() => http.put(`/config/menu/${m.key}`, m), 'common.saved')) !== undefined) { editor.value = null; await load(); session.loadMe() }
}
async function toggleVisible(i: Item, v: boolean) { i.isVisible = v; await notify.attempt(() => http.put(`/config/menu/${i.key}`, i)); session.loadMe() }
async function reset(i: Item) {
  if (!(await notify.ask(i.isCustom ? 'common.confirmDelete' : 'admin.confirmResetMenu', { danger: i.isCustom }))) return
  if ((await notify.attempt(() => http.delete(`/config/menu/${i.key}`), 'common.done')) !== undefined) { await load(); session.loadMe() }
}
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.menus')" :subtitle="$t('admin.menusSubtitle')">
      <Button v-if="dirtyOrder" :label="$t('admin.saveOrder')" icon="pi pi-check" @click="saveOrder" />
      <Button :label="$t('admin.newMenuItem')" icon="pi pi-plus" outlined @click="edit()" />
    </PageHeader>
    <div class="space-y-3">
      <div v-for="(g, gi) in groups" :key="g.key" class="hcm-card !p-3">
        <div class="flex items-center gap-2">
          <i :class="g.icon" :style="g.accentColor ? { color: g.accentColor } : undefined" /><span class="font-semibold">{{ loc(g.label) }}</span>
          <Tag v-if="g.isCustom" :value="$t('admin.custom')" severity="info" class="!text-[10px]" /><Tag v-else-if="g.isOverridden" :value="$t('admin.customized')" severity="secondary" class="!text-[10px]" />
          <span class="flex-1" />
          <Button icon="pi pi-arrow-up" text rounded size="small" :aria-label="$t('common.previous')" @click="move(groups, gi, -1)" /><Button icon="pi pi-arrow-down" text rounded size="small" :aria-label="$t('common.next')" @click="move(groups, gi, 1)" />
          <ToggleSwitch :model-value="g.isVisible" @update:model-value="v => toggleVisible(g, v)" />
          <Button icon="pi pi-pencil" text rounded size="small" :aria-label="$t('common.edit')" @click="edit(g)" />
          <Button v-if="g.isOverridden || g.isCustom" icon="pi pi-undo" text rounded size="small" v-tooltip="$t('admin.reset')" @click="reset(g)" />
        </div>
        <div class="mt-2 space-y-1 ps-6">
          <div v-for="(c, ci) in childrenOf(g.key)" :key="c.key" class="flex items-center gap-2 rounded px-2 py-1 text-sm hover:bg-surface-50 dark:hover:bg-surface-800" :class="c.isVisible ? '' : 'opacity-50'">
            <i :class="c.icon" class="text-surface-500" /><span>{{ loc(c.label) }}</span><code class="text-[10px] text-surface-400" dir="ltr">{{ c.route }}</code>
            <i v-if="c.showInMobileTabBar" v-tooltip="$t('fields.showInMobileTabBar')" class="pi pi-mobile text-xs text-primary-500" />
            <span class="flex-1" />
            <Button icon="pi pi-arrow-up" text rounded size="small" :aria-label="$t('common.previous')" @click="move(childrenOf(g.key), ci, -1)" /><Button icon="pi pi-arrow-down" text rounded size="small" :aria-label="$t('common.next')" @click="move(childrenOf(g.key), ci, 1)" />
            <ToggleSwitch :model-value="c.isVisible" @update:model-value="v => toggleVisible(c, v)" />
            <Button icon="pi pi-pencil" text rounded size="small" :aria-label="$t('common.edit')" @click="edit(c)" />
            <Button v-if="c.isOverridden || c.isCustom" icon="pi pi-undo" text rounded size="small" v-tooltip="$t('admin.reset')" @click="reset(c)" />
          </div>
        </div>
      </div>
    </div>
    <Dialog :visible="!!editor" modal :header="$t('admin.menuItem')" :style="{ width: '40rem' }" :breakpoints="{ '768px': '96vw' }" @update:visible="v => !v && (editor = null)">
      <DynamicForm v-if="editor" :fields="fields" :model="editor" :is-edit="!!editor._edit" />
      <template #footer><Button :label="$t('common.cancel')" text severity="secondary" @click="editor = null" /><Button :label="$t('common.save')" :disabled="!editor?.key || !editor?.label?.en" @click="save" /></template>
    </Dialog>
  </div>
</template>
