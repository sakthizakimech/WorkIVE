<script setup lang="ts">
import { watch } from 'vue'
import { useRoute } from 'vue-router'
import { useI18n } from 'vue-i18n'
import Toast from 'primevue/toast'
import ConfirmDialog from 'primevue/confirmdialog'
import { auth } from '@/api/http'
import { useSession } from '@/stores/session'
import { useUi } from '@/stores/ui'
import { router } from '@/router'

const session = useSession()
const ui = useUi()
const route = useRoute()
const { t } = useI18n()

auth.onUnauthenticated(() => {
  session.expire()
  if (!route.meta.public) router.push({ path: '/login', query: { redirect: route.fullPath, expired: '1' } })
})

watch(() => [route.meta.title, ui.lang] as const, ([title]) => {
  const brand = session.me?.tenantName ?? 'WorkIVE HCM'
  document.title = title ? `${t(title)} · ${brand}` : brand
}, { immediate: true })
watch(() => session.me?.branding, b => ui.applyBranding(b ?? null), { immediate: true })
</script>

<template>
  <RouterView />
  <Toast position="top-center" />
  <ConfirmDialog :style="{ width: '28rem' }" :breakpoints="{ '640px': '94vw' }" />
</template>
