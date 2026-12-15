<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Select from 'primevue/select'
import Tag from 'primevue/tag'
import ProgressBar from 'primevue/progressbar'
import PageHeader from '@/components/PageHeader.vue'
import { http } from '@/api/http'
import { resolveOptions, enumLabel, type Option } from '@/resources/options'
import { P } from '@/utils/permissions'
import { useSession } from '@/stores/session'
import { useNotify } from '@/composables/useNotify'

interface Profile { id: string; name: string; subdomain: string; status: string; defaultCulture: string; defaultTimeZone: string; baseCurrency: string; primaryCountryCode: string | null; contactEmail: string | null; storageUsedBytes: number }
interface Onboarding { currentStep: number; isComplete: boolean; steps: { number: number; key: string; done: boolean }[] }
const session = useSession()
const notify = useNotify()
const profile = ref<Profile | null>(null)
const form = reactive({ name: '', defaultCulture: 'en', defaultTimeZone: 'Asia/Dubai', contactEmail: '' as string | null })
const onboarding = ref<Onboarding | null>(null)
const timeZones = ref<Option[]>([])
const languages = ref<Option[]>([])
const canManage = computed(() => session.can(P.Tenant.Manage))
async function load() {
  const p = await notify.attempt(() => http.get<Profile>('/tenant/profile'))
  if (p) { profile.value = p; Object.assign(form, { name: p.name, defaultCulture: p.defaultCulture, defaultTimeZone: p.defaultTimeZone, contactEmail: p.contactEmail }) }
  if (canManage.value) onboarding.value = (await notify.attempt(() => http.get<Onboarding>('/tenant/onboarding'))) ?? null
}
onMounted(async () => { [timeZones.value, languages.value] = await Promise.all([resolveOptions('timeZones'), resolveOptions('languages')]); load() })
const save = async () => { if ((await notify.attempt(() => http.put('/tenant/profile', form), 'common.saved')) !== undefined) load() }
async function completeStep(key: string) {
  const r = await notify.attempt(() => http.post<Onboarding>(`/tenant/onboarding/${key}`))
  if (r) onboarding.value = r
}
const progress = computed(() => (onboarding.value ? Math.round((onboarding.value.steps.filter(s => s.done).length / Math.max(1, onboarding.value.steps.length)) * 100) : 0))
const stepRoute: Record<string, string> = { company: '/admin/company', organization: '/organization', countries: '/organization', leave: '/leave/types', attendance: '/attendance/shifts', payroll: '/payroll/components', employees: '/employees/import', users: '/admin/users', workflow: '/admin/workflows', branding: '/admin/branding' }
const mb = (b: number) => `${(b / 1048576).toFixed(1)} MB`

</script>

<template>
  <div>
    <PageHeader :title="$t('nav.company')" :subtitle="profile ? `${profile.subdomain} · ${enumLabel('TenantStatus', profile.status)}` : ''" />
    <div class="grid gap-4 lg:grid-cols-2">
      <div v-if="canManage" class="hcm-card space-y-3">
        <h3 class="font-semibold">{{ $t('admin.companyProfile') }}</h3>
        <div><label class="hcm-label">{{ $t('fields.name') }}</label><InputText v-model="form.name" class="w-full" /></div>
        <div><label class="hcm-label">{{ $t('fields.contactEmail') }}</label><InputText v-model="form.contactEmail" type="email" class="w-full" dir="ltr" /></div>
        <div class="grid gap-3 sm:grid-cols-2">
          <div><label class="hcm-label">{{ $t('fields.defaultCulture') }}</label><Select v-model="form.defaultCulture" :options="languages" option-label="label" option-value="value" class="w-full" /></div>
          <div><label class="hcm-label">{{ $t('fields.defaultTimeZone') }}</label><Select v-model="form.defaultTimeZone" :options="timeZones" option-label="label" option-value="value" filter class="w-full" /></div>
        </div>
        <dl v-if="profile" class="grid grid-cols-2 gap-2 text-sm">
          <dt class="text-surface-500">{{ $t('fields.baseCurrency') }}</dt><dd>{{ profile.baseCurrency }}</dd>
          <dt class="text-surface-500">{{ $t('fields.countryCode') }}</dt><dd>{{ profile.primaryCountryCode ?? '—' }}</dd>
          <dt class="text-surface-500">{{ $t('admin.storageUsed') }}</dt><dd>{{ mb(profile.storageUsedBytes) }}</dd>
        </dl>
        <div class="flex justify-end"><Button :label="$t('common.save')" icon="pi pi-check" :disabled="!form.name" @click="save" /></div>
      </div>
      <div v-if="onboarding" class="hcm-card">
        <div class="mb-2 flex items-center justify-between"><h3 class="font-semibold">{{ $t('admin.setupChecklist') }}</h3><Tag v-if="onboarding.isComplete" :value="$t('common.completed')" severity="success" /></div>
        <ProgressBar :value="progress" class="mb-3 !h-2" :show-value="false" />
        <ol class="space-y-1">
          <li v-for="s in onboarding.steps" :key="s.key" class="flex items-center gap-3 rounded-lg px-2 py-1.5 hover:bg-surface-50 dark:hover:bg-surface-800">
            <i :class="s.done ? 'pi pi-check-circle text-green-600' : 'pi pi-circle text-surface-400'" />
            <RouterLink v-if="stepRoute[s.key]" :to="stepRoute[s.key]" class="flex-1 text-sm hover:underline">{{ $t(`admin.onboarding.${s.key}`) }}</RouterLink>
            <span v-else class="flex-1 text-sm">{{ $t(`admin.onboarding.${s.key}`) }}</span>
            <Button v-if="!s.done" :label="$t('admin.markDone')" text size="small" @click="completeStep(s.key)" />
          </li>
        </ol>
      </div>
      <div v-if="session.can(P.Settings.Import)" class="hcm-card flex flex-wrap items-center gap-3 lg:col-span-2">
        <div class="flex-1"><h3 class="font-semibold">{{ $t('admin.configPackage') }}</h3><p class="text-sm text-surface-500">{{ $t('admin.configPackageHint') }}</p></div>
        <RouterLink to="/admin/settings"><Button :label="$t('nav.settings')" icon="pi pi-arrow-right" outlined /></RouterLink>
      </div>
    </div>
  </div>
</template>
