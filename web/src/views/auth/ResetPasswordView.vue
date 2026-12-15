<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Password from 'primevue/password'
import Button from 'primevue/button'
import Message from 'primevue/message'
import { http, ApiError } from '@/api/http'

const route = useRoute()
const router = useRouter()
const password = ref('')
const confirm = ref('')
const error = ref<string | null>(null)
const busy = ref(false)

async function submit() {
  if (password.value !== confirm.value) { error.value = 'auth.passwordsDiffer'; return }
  busy.value = true
  error.value = null
  try {
    await http.post('/auth/reset-password', { tenant: route.query.tenant ?? null, email: route.query.email, token: route.query.token, newPassword: password.value })
    router.replace({ path: '/login', query: { reset: '1' } })
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : String(e)
  } finally { busy.value = false }
}
</script>

<template>
  <div>
    <h1 class="text-2xl font-semibold">{{ $t('auth.resetPassword') }}</h1>
    <p class="mt-1 text-surface-500" dir="ltr">{{ route.query.email }}</p>
    <Message v-if="error" severity="error" class="mt-5" :closable="false">{{ $te(error) ? $t(error) : error }}</Message>
    <form class="mt-6 space-y-4" @submit.prevent="submit">
      <div>
        <label class="mb-1 block text-sm font-medium" for="pw">{{ $t('auth.newPassword') }}</label>
        <Password v-model="password" input-id="pw" toggle-mask required fluid autocomplete="new-password" />
      </div>
      <div>
        <label class="mb-1 block text-sm font-medium" for="pw2">{{ $t('auth.confirmPassword') }}</label>
        <Password v-model="confirm" input-id="pw2" :feedback="false" toggle-mask required fluid autocomplete="new-password" />
      </div>
      <Button type="submit" :label="$t('auth.resetPassword')" :loading="busy" fluid />
    </form>
  </div>
</template>
