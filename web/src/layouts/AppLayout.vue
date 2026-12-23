<script setup lang="ts">
import EmptyState from '@/components/EmptyState.vue'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Menu from 'primevue/menu'
import Avatar from 'primevue/avatar'
import Drawer from 'primevue/drawer'
import Select from 'primevue/select'
import OverlayBadge from 'primevue/overlaybadge'
import Message from 'primevue/message'
import NavTree from '@/components/NavTree.vue'
import NotificationBell from '@/components/NotificationBell.vue'
import EmployeePicker from '@/components/EmployeePicker.vue'
import { useSession } from '@/stores/session'
import { useUi } from '@/stores/ui'
import { useNotifications } from '@/stores/notifications'
import { auth, http, loginAddress } from '@/api/http'
import { LANGUAGES, mergeOverrides, type Lang } from '@/i18n'
import { initials } from '@/utils/format'
import { offlinePunches } from '@/utils/offlinePunches'
import { P } from '@/utils/permissions'
import { SWITCH_EMAIL_KEY } from '@/utils/switchOrganization'
import { useToast } from 'primevue/usetoast'

const session = useSession()
const ui = useUi()
const notifications = useNotifications()
const route = useRoute()
const router = useRouter()
const { t } = useI18n()
const toast = useToast()

const userMenu = ref<InstanceType<typeof Menu> | null>(null)
const online = ref(navigator.onLine)
const setOnline = () => (online.value = navigator.onLine)

const tabBar = computed(() => session.flatMenu.filter(n => n.showInMobileTabBar && n.route).slice(0, 4))
const userItems = computed(() => [
  { label: t('nav.myProfile'), icon: 'pi pi-user', command: () => router.push('/me/profile') },
  { label: ui.dark ? t('common.lightMode') : t('common.darkMode'), icon: ui.dark ? 'pi pi-sun' : 'pi pi-moon', command: () => (ui.dark = !ui.dark) },
  ...LANGUAGES.filter(l => l.code !== ui.lang).map(l => ({ label: l.label, icon: 'pi pi-language', command: () => { ui.setLang(l.code); session.loadMe() } })),
  ...(session.me?.isPlatformAdmin ? [{ label: t('nav.platform'), icon: 'pi pi-server', command: () => router.push('/platform/tenants') }] : []),
  { separator: true },
  { label: t('auth.switchOrganization'), icon: 'pi pi-arrow-right-arrow-left', disabled: !online.value, command: switchOrganization },
  { label: t('auth.signOut'), icon: 'pi pi-sign-out', command: signOut }
])

// Company switcher: narrows lists, dashboards and reports to one company and those below it. Only shown with a choice to make.
const companyOptions = computed(() => [
  { value: null, label: t('company.all'), depth: 0 },
  ...session.companies.map(c => ({ value: c.id, label: `${c.name} (${c.countryCode})`, depth: c.depth }))
])
function pickCompany(id: string | null) {
  session.setCompany(id)
  // Every page reads the company from the request header: reload the current page's data from scratch.
  window.location.reload()
}

async function signOut() {
  await notifications.disconnect()
  await session.logout()
  router.push('/login')
}

/** Signs out and opens the sign-in page for another organization: each organization has its own account and password. */
async function switchOrganization() {
  // Clock-ins made offline belong to this account; they must reach it before somebody else signs in here.
  try { await offlinePunches.sync() } catch { /* reported below */ }
  if (offlinePunches.all().length) {
    toast.add({ severity: 'warn', summary: t('auth.switchPendingPunches'), life: 6000 })
    return
  }
  const email = session.me?.email
  await notifications.disconnect()
  await session.logout()
  auth.setTenant(null)
  if (email) sessionStorage.setItem(SWITCH_EMAIL_KEY, email)
  // A full page load also drops the previous organization's colours, wording and data.
  window.location.assign(`${loginAddress()}?switch=1`)
}

async function loadOverrides(lang: Lang) {
  try { mergeOverrides(lang, await http.get<Record<string, string>>(`/public/translations/${lang}`)) } catch { /* built-in wording */ }
}

let poll: ReturnType<typeof setInterval> | undefined
onMounted(async () => {
  window.addEventListener('online', setOnline)
  window.addEventListener('offline', setOnline)
  loadOverrides(ui.lang)
  if (session.platformOnly) return // notifications, approvals and punches belong to an organization
  await Promise.allSettled([notifications.refresh(), notifications.refreshInbox(), offlinePunches.sync()])
  notifications.connect()
  poll = setInterval(() => notifications.refreshInbox(), 120_000)
})
onBeforeUnmount(() => {
  window.removeEventListener('online', setOnline)
  window.removeEventListener('offline', setOnline)
  clearInterval(poll)
})
watch(() => ui.lang, async l => { await loadOverrides(l); await session.loadMe() })
watch(() => route.fullPath, () => (ui.mobileNavOpen = false))

const jump = ref<string | null>(null)
watch(jump, id => { if (id) { router.push(`/employees/${id}`); jump.value = null } })
</script>

<template>
  <div class="flex min-h-screen">
    <!-- Sidebar (desktop) -->
    <aside class="no-print sticky top-0 hidden h-screen shrink-0 flex-col transition-all duration-200 lg:flex" :class="ui.sidebarCollapsed ? 'w-[4.5rem]' : 'w-64'" style="background: var(--hcm-sidebar)">
      <div class="flex h-16 items-center gap-3 px-4">
        <img :src="session.me?.branding?.logoUrl || '/icon.svg'" alt="" class="h-9 w-9 shrink-0 rounded-lg bg-white/10 object-contain" />
        <span v-if="!ui.sidebarCollapsed" class="truncate font-semibold text-white">{{ session.me?.tenantName ?? 'WorkIVE' }}</span>
      </div>
      <nav class="flex-1 overflow-y-auto px-3 pb-4" :aria-label="$t('nav.main')">
        <NavTree :items="session.menu" :collapsed="ui.sidebarCollapsed" />
      </nav>
      <button type="button" class="m-3 flex items-center justify-center rounded-lg py-2 text-white/60 hover:bg-white/10 hover:text-white" :aria-label="$t('common.toggleSidebar')" @click="ui.sidebarCollapsed = !ui.sidebarCollapsed">
        <i class="pi" :class="ui.sidebarCollapsed ? 'pi-angle-double-right rtl:rotate-180' : 'pi-angle-double-left rtl:rotate-180'" />
      </button>
    </aside>

    <!-- Sidebar (mobile drawer) -->
    <Drawer v-model:visible="ui.mobileNavOpen" :position="ui.lang === 'ar' ? 'right' : 'left'" class="!w-72" :pt="{ root: { style: 'background: var(--hcm-sidebar)' }, header: { class: 'text-white' } }">
      <template #header><span class="font-semibold text-white">{{ session.me?.tenantName ?? 'WorkIVE' }}</span></template>
      <NavTree :items="session.menu" @navigate="ui.mobileNavOpen = false" />
    </Drawer>

    <div class="flex min-w-0 flex-1 flex-col">
      <header class="no-print sticky top-0 z-30 flex h-16 items-center gap-2 border-b border-surface-200 bg-surface-0/90 px-3 backdrop-blur sm:px-5 dark:border-surface-800 dark:bg-surface-900/90">
        <Button icon="pi pi-bars" text rounded severity="secondary" class="lg:!hidden" :aria-label="$t('nav.menu')" @click="ui.mobileNavOpen = true" />
        <div v-if="session.can(P.Employees.View)" class="hidden w-full max-w-sm md:block">
          <EmployeePicker v-model="jump" :placeholder="$t('common.searchPeople')" />
        </div>
        <div class="ms-auto flex items-center gap-1">
          <Select v-if="session.companies.length > 1" :model-value="session.company" :options="companyOptions" option-label="label" option-value="value"
            :aria-label="$t('company.switch')" size="small" class="me-1 max-w-56" :class="{ '!border-primary-500': session.company }" @update:model-value="pickCompany">
            <template #value="{ value }"><span class="flex items-center gap-2"><i class="pi pi-building text-surface-500" /><span class="truncate">{{ companyOptions.find(o => o.value === value)?.label ?? $t('company.all') }}</span></span></template>
            <template #option="{ option }"><span :style="{ paddingInlineStart: `${option.depth * 1}rem` }">{{ option.label }}</span></template>
          </Select>
          <RouterLink v-if="notifications.inboxCount" v-slot="{ navigate }" to="/approvals" custom>
            <OverlayBadge :value="notifications.inboxCount" severity="warn" size="small">
              <Button icon="pi pi-check-square" text rounded severity="secondary" :aria-label="$t('nav.approvals')" @click="navigate" />
            </OverlayBadge>
          </RouterLink>
          <NotificationBell v-if="!session.platformOnly" />
          <button type="button" class="ms-1 flex items-center gap-2 rounded-full p-1 pe-3 hover:bg-surface-100 dark:hover:bg-surface-800" aria-haspopup="true" @click="e => userMenu?.toggle(e)">
            <Avatar :label="initials(session.me?.displayName)" shape="circle" class="!bg-primary-600 !text-white" />
            <span class="hidden max-w-40 truncate text-sm font-medium sm:block">{{ session.me?.displayName }}</span>
            <i class="pi pi-angle-down text-xs text-surface-400" />
          </button>
          <Menu ref="userMenu" :model="userItems" popup />
        </div>
      </header>

      <Message v-if="!online" severity="warn" :closable="false" class="no-print m-3 mb-0">{{ $t('common.offline') }}</Message>
      <Message v-if="route.query.denied" severity="warn" class="no-print m-3 mb-0" @close="router.replace({ query: {} })">{{ $t('errors.forbidden') }}</Message>
      <Message v-if="session.mustChangePassword" severity="info" class="no-print m-3 mb-0">
        {{ $t('auth.mustChangePassword') }} <RouterLink to="/me/profile?tab=security" class="font-medium underline">{{ $t('auth.changePassword') }}</RouterLink>
      </Message>

      <main class="flex-1 p-3 pb-24 sm:p-5 lg:pb-6">
        <RouterView v-slot="{ Component }">
          <EmptyState v-if="route.meta.employee && !session.me?.employeeId" icon="pi pi-id-card" :title="$t(route.meta.title ?? 'nav.home')" :message="$t('documents.noEmployee')" />
          <component :is="Component" v-else :key="route.path" />
        </RouterView>
      </main>
    </div>

    <!-- Mobile tab bar -->
    <nav v-if="tabBar.length" class="no-print safe-bottom fixed inset-x-0 bottom-0 z-40 flex border-t border-surface-200 bg-surface-0 lg:hidden dark:border-surface-800 dark:bg-surface-900" :aria-label="$t('nav.quick')">
      <RouterLink v-for="n in tabBar" :key="n.key" :to="n.route!" class="flex flex-1 flex-col items-center gap-0.5 py-2 text-[11px]"
        :class="route.path === n.route ? 'text-primary-600' : 'text-surface-500'">
        <i :class="n.icon" class="text-lg" />
        <span class="truncate">{{ n.label }}</span>
      </RouterLink>
      <button type="button" class="flex flex-1 flex-col items-center gap-0.5 py-2 text-[11px] text-surface-500" @click="ui.mobileNavOpen = true">
        <i class="pi pi-th-large text-lg" /><span>{{ $t('nav.more') }}</span>
      </button>
    </nav>
  </div>
</template>
