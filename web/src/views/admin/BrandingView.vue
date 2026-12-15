<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import ColorPicker from 'primevue/colorpicker'
import SelectButton from 'primevue/selectbutton'
import FileUpload, { type FileUploadSelectEvent } from 'primevue/fileupload'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import type { Branding } from '@/api/types'
import { useNotify } from '@/composables/useNotify'
import { useSession } from '@/stores/session'
import { useUi } from '@/stores/ui'

const notify = useNotify()
const session = useSession()
const ui = useUi()
const b = reactive<Branding>({ logoUrl: null, primaryColor: '#0f766e', accentColor: '#f59e0b', sidebarColor: '#0b1f2a', loginBackgroundUrl: null, loginTagline: null, theme: 'system' })
const saving = ref(false)
onMounted(async () => {
  const p = await notify.attempt(() => http.get<{ branding: Branding }>('/tenant/profile'))
  if (p?.branding) Object.assign(b, p.branding)
})
const hex = (v: string) => (v.startsWith('#') ? v : `#${v}`)
async function upload(e: FileUploadSelectEvent, target: 'logoUrl' | 'loginBackgroundUrl') {
  const file = (e.files as File[])[0]
  if (!file) return
  const stored = await notify.attempt(() => http.upload<{ id: string }>('/files', file, { category: 'branding', isPublic: 'true' }))
  if (stored) b[target] = `/api/v1/public/files/${stored.id}`
}
const preview = () => ui.applyBranding({ ...b, primaryColor: hex(b.primaryColor), accentColor: hex(b.accentColor), sidebarColor: hex(b.sidebarColor) })
async function save() {
  saving.value = true
  const body = { ...b, primaryColor: hex(b.primaryColor), accentColor: hex(b.accentColor), sidebarColor: hex(b.sidebarColor) }
  if ((await notify.attempt(() => http.put('/config/branding', body), 'common.saved')) !== undefined) { await session.loadMe(); ui.applyBranding(body) }
  saving.value = false
}
const themes = [{ value: 'light', label: 'admin.themeLight' }, { value: 'dark', label: 'admin.themeDark' }, { value: 'system', label: 'admin.themeSystem' }]
</script>

<template>
  <div>
    <PageHeader :title="$t('nav.branding')" :subtitle="$t('admin.brandingSubtitle')">
      <Button :label="$t('admin.preview')" icon="pi pi-eye" outlined @click="preview" />
      <Button :label="$t('common.save')" icon="pi pi-check" :loading="saving" @click="save" />
    </PageHeader>
    <div class="grid gap-4 lg:grid-cols-2">
      <div class="hcm-card space-y-4">
        <div v-for="c in (['primaryColor', 'accentColor', 'sidebarColor'] as const)" :key="c" class="flex items-center gap-3">
          <ColorPicker :model-value="b[c].replace('#', '')" @update:model-value="v => (b[c] = hex(String(v)))" />
          <InputText v-model="b[c]" class="w-32 font-mono" dir="ltr" />
          <span class="text-sm">{{ $t(`fields.${c}`) }}</span>
        </div>
        <div><label class="hcm-label">{{ $t('fields.theme') }}</label>
          <SelectButton v-model="b.theme" :options="themes" option-label="label" option-value="value" :allow-empty="false"><template #option="{ option }">{{ $t(option.label) }}</template></SelectButton>
        </div>
        <div><label class="hcm-label">{{ $t('fields.loginTagline') }}</label><InputText v-model="b.loginTagline" class="w-full" /></div>
        <div v-for="f in (['logoUrl', 'loginBackgroundUrl'] as const)" :key="f">
          <label class="hcm-label">{{ $t(`fields.${f}`) }}</label>
          <div class="flex gap-2"><InputText v-model="b[f]" class="flex-1" dir="ltr" /><FileUpload mode="basic" accept="image/*" :max-file-size="2000000" auto custom-upload :choose-label="$t('common.upload')" @select="e => upload(e, f)" /></div>
        </div>
      </div>
      <div class="hcm-card">
        <p class="mb-2 text-sm font-medium">{{ $t('admin.preview') }}</p>
        <div class="flex h-72 overflow-hidden rounded-xl border border-surface-200 dark:border-surface-700">
          <div class="flex w-40 flex-col gap-2 p-3 text-white" :style="{ background: hex(b.sidebarColor) }">
            <img :src="b.logoUrl || '/icon.svg'" alt="" class="h-8 w-8 rounded bg-white/10 object-contain" />
            <div v-for="i in 4" :key="i" class="h-2.5 rounded bg-white/20" :style="i === 1 ? { background: hex(b.accentColor) } : undefined" />
          </div>
          <div class="flex-1 space-y-3 p-4">
            <div class="h-3 w-1/2 rounded bg-surface-200 dark:bg-surface-700" />
            <div class="flex gap-2"><span class="rounded-lg px-3 py-1.5 text-xs text-white" :style="{ background: hex(b.primaryColor) }">{{ $t('common.save') }}</span><span class="rounded-lg border px-3 py-1.5 text-xs" :style="{ borderColor: hex(b.primaryColor), color: hex(b.primaryColor) }">{{ $t('common.cancel') }}</span></div>
            <div class="h-20 rounded-lg" :style="{ background: `linear-gradient(135deg, ${hex(b.primaryColor)}22, ${hex(b.accentColor)}22)` }" />
          </div>
        </div>
        <div v-if="b.loginBackgroundUrl" class="mt-3 h-24 rounded-lg bg-cover bg-center" :style="{ backgroundImage: `url(${b.loginBackgroundUrl})` }" />
      </div>
    </div>
  </div>
</template>
