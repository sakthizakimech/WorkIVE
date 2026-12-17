<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import InputText from 'primevue/inputtext'
import InputNumber from 'primevue/inputnumber'
import Password from 'primevue/password'
import Select from 'primevue/select'
import Checkbox from 'primevue/checkbox'
import Button from 'primevue/button'
import Message from 'primevue/message'
import { http, ApiError } from '@/api/http'
import { useSession } from '@/stores/session'
import { fmtMoney } from '@/utils/format'

interface Plan { code: string; name: string; tier: string; description: string | null; maxEmployees: number; trialDays: number; modules: string[]; prices: { currency: string; monthlyPerEmployee: number }[] }
const session = useSession()
const router = useRouter()
const plans = ref<Plan[]>([])
const form = reactive({
  companyName: '', subdomain: '', countryCode: 'AE', baseCurrency: 'AED', culture: 'en', timeZone: 'Asia/Dubai',
  adminName: '', adminEmail: '', adminPassword: '', adminPhone: '', planCode: 'pro', estimatedEmployees: 50, acceptTerms: false
})
const countries = [
  { code: 'AE', name: 'United Arab Emirates', currency: 'AED', tz: 'Asia/Dubai', culture: 'en' },
  { code: 'IN', name: 'India', currency: 'INR', tz: 'Asia/Kolkata', culture: 'en' },
  { code: 'SA', name: 'Saudi Arabia', currency: 'SAR', tz: 'Asia/Riyadh', culture: 'ar' },
  { code: 'QA', name: 'Qatar', currency: 'QAR', tz: 'Asia/Qatar', culture: 'en' },
  { code: 'KW', name: 'Kuwait', currency: 'KWD', tz: 'Asia/Kuwait', culture: 'ar' },
  { code: 'BH', name: 'Bahrain', currency: 'BHD', tz: 'Asia/Bahrain', culture: 'en' },
  { code: 'OM', name: 'Oman', currency: 'OMR', tz: 'Asia/Muscat', culture: 'ar' },
  { code: 'EG', name: 'Egypt', currency: 'EGP', tz: 'Africa/Cairo', culture: 'ar' },
  { code: 'GB', name: 'United Kingdom', currency: 'GBP', tz: 'Europe/London', culture: 'en' },
  { code: 'SG', name: 'Singapore', currency: 'SGD', tz: 'Asia/Singapore', culture: 'en' },
  { code: 'SG', name: 'Singapore', currency: 'SGD', tz: 'Asia/Singapore', culture: 'en' }
]
const available = ref<boolean | null>(null)
const errors = ref<Record<string, string>>({})
const error = ref<string | null>(null)
const busy = ref(false)

onMounted(async () => { try { plans.value = await http.get<Plan[]>('/public/plans') } catch { plans.value = [] } })
watch(() => form.countryCode, c => { const x = countries.find(k => k.code === c); if (x) Object.assign(form, { baseCurrency: x.currency, timeZone: x.tz, culture: x.culture }) })
watch(() => form.companyName, n => { if (!form.subdomain || form.subdomain === slug(n.slice(0, -1))) form.subdomain = slug(n) })
let timer: ReturnType<typeof setTimeout> | undefined
watch(() => form.subdomain, s => {
  available.value = null
  clearTimeout(timer)
  if (s.length >= 3) timer = setTimeout(async () => { try { available.value = await http.get<boolean>(`/public/subdomains/${s}`) } catch { available.value = null } }, 400)
})
function slug(s: string) { return s.toLowerCase().normalize('NFKD').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 30) }
const price = (p: Plan) => { const x = p.prices.find(pr => pr.currency === form.baseCurrency) ?? p.prices.find(pr => pr.currency === 'USD') ?? p.prices[0]; return x ? fmtMoney(x.monthlyPerEmployee, x.currency) : '' }
const selectedPlan = computed(() => plans.value.find(p => p.code === form.planCode))

async function submit() {
  busy.value = true
  errors.value = {}
  error.value = null
  try {
    const res = await http.post<{ subdomain: string }>('/public/signup', form)
    const outcome = await session.login(res.subdomain, form.adminEmail, form.adminPassword)
    router.replace(outcome.kind === 'ok' ? '/admin/company?welcome=1' : '/login')
  } catch (e) {
    if (e instanceof ApiError) { errors.value = e.fieldErrors; error.value = e.message } else error.value = String(e)
  } finally { busy.value = false }
}
</script>

<template>
  <div>
    <h1 class="text-2xl font-semibold">{{ $t('auth.signUp') }}</h1>
    <p class="mt-1 text-surface-500">{{ $t('auth.signUpHint', { days: selectedPlan?.trialDays ?? 14 }) }}</p>
    <Message v-if="error" severity="error" class="mt-4" :closable="false">{{ error }}</Message>
    <form class="mt-6 space-y-4" @submit.prevent="submit">
      <div>
        <label class="mb-1 block text-sm font-medium">{{ $t('fields.companyName') }}</label>
        <InputText v-model="form.companyName" required fluid :invalid="!!errors.companyName" />
      </div>
      <div>
        <label class="mb-1 block text-sm font-medium">{{ $t('fields.subdomain') }}</label>
        <div class="flex items-center gap-2" dir="ltr">
          <InputText v-model="form.subdomain" required fluid :invalid="available === false || !!errors.subdomain" />
          <i v-if="available === true" class="pi pi-check-circle text-green-500" /><i v-else-if="available === false" class="pi pi-times-circle text-red-500" />
        </div>
        <small class="text-surface-500">{{ available === false ? $t('auth.subdomainTaken') : $t('auth.subdomainHint') }}</small>
      </div>
      <div class="grid grid-cols-2 gap-3">
        <div>
          <label class="mb-1 block text-sm font-medium">{{ $t('fields.country') }}</label>
          <Select v-model="form.countryCode" :options="countries" option-label="name" option-value="code" fluid />
        </div>
        <div>
          <label class="mb-1 block text-sm font-medium">{{ $t('fields.estimatedEmployees') }}</label>
          <InputNumber v-model="form.estimatedEmployees" :min="1" fluid />
        </div>
      </div>
      <div class="grid grid-cols-2 gap-3">
        <div>
          <label class="mb-1 block text-sm font-medium">{{ $t('fields.adminName') }}</label>
          <InputText v-model="form.adminName" required fluid :invalid="!!errors.adminName" />
        </div>
        <div>
          <label class="mb-1 block text-sm font-medium">{{ $t('fields.phone') }}</label>
          <InputText v-model="form.adminPhone" fluid dir="ltr" />
        </div>
      </div>
      <div>
        <label class="mb-1 block text-sm font-medium">{{ $t('fields.workEmail') }}</label>
        <InputText v-model="form.adminEmail" type="email" required fluid dir="ltr" :invalid="!!errors.adminEmail" />
      </div>
      <div>
        <label class="mb-1 block text-sm font-medium">{{ $t('fields.password') }}</label>
        <Password v-model="form.adminPassword" toggle-mask required fluid autocomplete="new-password" :invalid="!!errors.adminPassword" />
        <small v-if="errors.adminPassword" class="text-red-500">{{ errors.adminPassword }}</small>
      </div>
      <div v-if="plans.length">
        <label class="mb-2 block text-sm font-medium">{{ $t('fields.plan') }}</label>
        <div class="grid grid-cols-2 gap-2">
          <button v-for="p in plans" :key="p.code" type="button" class="rounded-lg border p-3 text-start transition"
            :class="form.planCode === p.code ? 'border-primary-500 bg-primary-50 dark:bg-primary-900/20' : 'border-surface-200 hover:border-primary-300 dark:border-surface-700'" @click="form.planCode = p.code">
            <span class="block font-medium">{{ p.name }}</span>
            <span class="block text-xs text-surface-500">{{ price(p) }} {{ $t('billing.perEmployeeMonth') }}</span>
          </button>
        </div>
      </div>
      <label class="flex items-start gap-2 text-sm">
        <Checkbox v-model="form.acceptTerms" binary input-id="terms" />
        <span>{{ $t('auth.acceptTerms') }}</span>
      </label>
      <Button type="submit" :label="$t('auth.createAccount')" :loading="busy" :disabled="!form.acceptTerms || available === false" fluid />
    </form>
    <RouterLink to="/login" class="mt-6 inline-block text-sm text-primary-600 hover:underline">{{ $t('auth.haveAccount') }}</RouterLink>
  </div>
</template>
