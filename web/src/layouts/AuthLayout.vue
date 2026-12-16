<script setup lang="ts">
import { onMounted, ref } from 'vue'
import Select from 'primevue/select'
import { http, auth } from '@/api/http'
import type { PublicTenantInfo } from '@/api/types'
import { LANGUAGES, type Lang } from '@/i18n'
import { useUi } from '@/stores/ui'

const ui = useUi()
const tenant = ref<PublicTenantInfo | null>(null)

onMounted(async () => {
  const sub = auth.tenant
  if (!sub) return
  try {
    const info = await http.get<PublicTenantInfo | null>(`/public/tenants/${sub}`)
    tenant.value = info?.branding ? info : null
    if (tenant.value) ui.applyBranding(tenant.value.branding)
  } catch { tenant.value = null }
})
</script>

<template>
  <div class="grid min-h-screen lg:grid-cols-2">
    <aside class="relative hidden overflow-hidden bg-primary-700 lg:block"
      :style="tenant?.branding?.loginBackgroundUrl ? { backgroundImage: `url(${tenant.branding.loginBackgroundUrl})`, backgroundSize: 'cover', backgroundPosition: 'center' } : undefined">
      <div class="absolute inset-0 bg-gradient-to-br from-primary-800/90 via-primary-700/80 to-primary-500/70" />
      <div class="relative flex h-full flex-col justify-between p-12 text-white">
        <div class="flex items-center gap-3">
          <img v-if="tenant?.branding?.logoUrl" :src="tenant.branding.logoUrl" alt="" class="h-10 w-auto rounded bg-white/90 p-1" />
          <img v-else src="/icon.svg" alt="" class="h-10 w-10" />
          <span class="text-lg font-semibold">{{ tenant?.name ?? 'WorkIVE HCM' }}</span>
        </div>
        <div class="max-w-md">
          <h2 class="text-3xl font-semibold leading-tight">{{ tenant?.branding?.loginTagline || $t('auth.tagline') }}</h2>
          <ul class="mt-8 space-y-3 text-primary-50">
            <li v-for="k in ['selfService', 'approvals', 'payroll', 'insights']" :key="k" class="flex items-center gap-3">
              <i class="pi pi-check-circle text-primary-200" />{{ $t(`auth.feature.${k}`) }}
            </li>
          </ul>
        </div>
        <p class="text-sm text-primary-100">© {{ new Date().getFullYear() }} WorkIVE</p>
      </div>
    </aside>
    <main class="flex min-h-screen flex-col bg-surface-0 dark:bg-surface-950">
      <div class="flex justify-end p-4">
        <Select :model-value="ui.lang" :options="LANGUAGES" option-label="label" option-value="code" size="small" class="w-36" :aria-label="$t('common.language')"
          @update:model-value="(l: Lang) => ui.setLang(l)" />
      </div>
      <div class="flex flex-1 items-center justify-center px-6 pb-12">
        <div class="w-full max-w-md"><RouterView :tenant="tenant" /></div>
      </div>
    </main>
  </div>
</template>
