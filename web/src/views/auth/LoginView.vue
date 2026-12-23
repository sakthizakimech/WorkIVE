<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import InputText from 'primevue/inputtext'
import Password from 'primevue/password'
import Button from 'primevue/button'
import Message from 'primevue/message'
import InputOtp from 'primevue/inputotp'
import Divider from 'primevue/divider'
import { auth, resolveTenantFromHost } from '@/api/http'
import type { PublicTenantInfo, TenantChoice } from '@/api/types'
import { SWITCH_EMAIL_KEY } from '@/utils/switchOrganization'
import { useSession, type LoginOutcome } from '@/stores/session'
import { enabledProviders, signInWithPopup, type SsoProvider } from '@/utils/sso'

const props = defineProps<{ tenant?: PublicTenantInfo | null }>()
const session = useSession()
const router = useRouter()
const route = useRoute()
const { t, te } = useI18n()

const step = ref<'credentials' | 'mfa' | 'tenant'>('credentials')
const tenantCode = ref(auth.tenant ?? '')
// Hidden only when the address itself names the organisation: a remembered one must stay editable, or platform admins cannot sign in.
const hostTenant = computed(() => !!props.tenant && !!resolveTenantFromHost())
const switching = !!route.query.switch
const email = ref(switching ? sessionStorage.getItem(SWITCH_EMAIL_KEY) ?? '' : '')
sessionStorage.removeItem(SWITCH_EMAIL_KEY)
const password = ref('')
const code = ref('')
const useRecovery = ref(false)
const challenge = ref('')
const tenants = ref<TenantChoice[]>([])
const busy = ref(false)
const error = ref<string | null>(route.query.expired ? t('auth.sessionExpired') : null)
const providers = enabledProviders()

async function handle(outcome: LoginOutcome) {
  switch (outcome.kind) {
    case 'ok': router.replace((route.query.redirect as string) || '/'); break
    case 'mfa': challenge.value = outcome.challenge; step.value = 'mfa'; error.value = null; break
    case 'tenants': tenants.value = outcome.tenants; step.value = 'tenant'; error.value = null; break
    case 'error': error.value = te(`errors.${outcome.code}`) ? t(`errors.${outcome.code}`) : outcome.message ?? t('errors.invalid_credentials')
  }
}
async function run(fn: () => Promise<LoginOutcome>) {
  busy.value = true
  try { await handle(await fn()) } catch (e) { error.value = e instanceof Error ? e.message : String(e) } finally { busy.value = false }
}
const submit = () => run(() => session.login(tenantCode.value.trim() || null, email.value.trim(), password.value))
const submitMfa = () => run(() => session.verifyMfa(challenge.value, code.value.trim(), useRecovery.value))
const pickTenant = (c: TenantChoice) => { tenantCode.value = c.subdomain; submit() }
async function sso(p: SsoProvider) {
  try {
    const token = await signInWithPopup(p)
    await run(() => session.externalLogin(p, token, tenantCode.value.trim() || null))
  } catch (e) {
    if ((e as Error).message !== 'cancelled') error.value = t('errors.sso_failed')
  }
}
</script>

<template>
  <div>
    <h1 class="text-2xl font-semibold text-surface-900 dark:text-surface-0">{{ step === 'mfa' ? $t('auth.twoStep') : step === 'tenant' ? $t('auth.chooseOrganization') : $t('auth.welcome') }}</h1>
    <p class="mt-1 text-surface-500">{{ step === 'mfa' ? $t('auth.enterCode') : step === 'tenant' ? $t('auth.multipleOrganizations') : $t('auth.signInHint') }}</p>

    <Message v-if="switching && step === 'credentials' && !error" severity="info" class="mt-5" :closable="false">{{ $t('auth.switchHint') }}</Message>
    <Message v-if="error" severity="error" class="mt-5" :closable="false">{{ error }}</Message>

    <form v-if="step === 'credentials'" class="mt-6 space-y-4" @submit.prevent="submit">
      <div v-if="!hostTenant">
        <label for="tenant" class="mb-1 block text-sm font-medium">{{ $t('auth.organization') }}</label>
        <InputText id="tenant" v-model="tenantCode" autocomplete="organization" :placeholder="$t('auth.organizationPlaceholder')" fluid dir="ltr" :autofocus="switching" />
        <small class="text-surface-500">{{ $t('auth.organizationHint') }}</small>
      </div>
      <div>
        <label for="email" class="mb-1 block text-sm font-medium">{{ $t('fields.email') }}</label>
        <InputText id="email" v-model="email" type="email" autocomplete="username" required fluid dir="ltr" :autofocus="!switching" />
      </div>
      <div>
        <div class="mb-1 flex items-center justify-between">
          <label for="password" class="text-sm font-medium">{{ $t('fields.password') }}</label>
          <RouterLink to="/forgot-password" class="text-sm text-primary-600 hover:underline">{{ $t('auth.forgotPassword') }}</RouterLink>
        </div>
        <Password v-model="password" input-id="password" :feedback="false" toggle-mask autocomplete="current-password" required fluid />
      </div>
      <Button type="submit" :label="$t('auth.signIn')" icon="pi pi-sign-in" :loading="busy" fluid />
      <template v-if="providers.length">
        <Divider align="center"><span class="text-xs text-surface-500">{{ $t('auth.orContinueWith') }}</span></Divider>
        <div class="grid gap-2" :class="providers.length > 1 ? 'grid-cols-2' : ''">
          <Button v-for="p in providers" :key="p" :label="p" :icon="p === 'Google' ? 'pi pi-google' : 'pi pi-microsoft'" severity="secondary" outlined @click="sso(p)" />
        </div>
      </template>
      <p class="pt-2 text-center text-sm text-surface-500">{{ $t('auth.newCompany') }} <RouterLink to="/signup" class="font-medium text-primary-600 hover:underline">{{ $t('auth.startTrial') }}</RouterLink></p>
    </form>

    <form v-else-if="step === 'mfa'" class="mt-6 space-y-4" @submit.prevent="submitMfa">
      <InputOtp v-if="!useRecovery" v-model="code" :length="6" integer-only class="justify-center" dir="ltr" />
      <InputText v-else v-model="code" :placeholder="$t('auth.recoveryCode')" fluid dir="ltr" />
      <Button type="submit" :label="$t('auth.verify')" :loading="busy" :disabled="!code" fluid />
      <div class="flex justify-between text-sm">
        <button type="button" class="text-primary-600 hover:underline" @click="useRecovery = !useRecovery; code = ''">{{ useRecovery ? $t('auth.useAuthenticator') : $t('auth.useRecoveryCode') }}</button>
        <button type="button" class="text-surface-500 hover:underline" @click="step = 'credentials'">{{ $t('common.back') }}</button>
      </div>
    </form>

    <div v-else class="mt-6 space-y-2">
      <button v-for="c in tenants" :key="c.tenantId" type="button" :disabled="busy"
        class="flex w-full items-center justify-between rounded-lg border border-surface-200 p-4 text-start hover:border-primary-400 hover:bg-primary-50 dark:border-surface-700 dark:hover:bg-surface-800"
        @click="pickTenant(c)">
        <span><span class="block font-medium">{{ c.name }}</span><span class="text-sm text-surface-500" dir="ltr">{{ c.subdomain }}</span></span>
        <i class="pi pi-chevron-right text-surface-400" />
      </button>
      <Button :label="$t('common.back')" text @click="step = 'credentials'" />
    </div>
  </div>
</template>
