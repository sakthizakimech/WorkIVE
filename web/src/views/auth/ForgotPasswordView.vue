<script setup lang="ts">
import { ref } from 'vue'
import InputText from 'primevue/inputtext'
import Button from 'primevue/button'
import Message from 'primevue/message'
import { auth, http } from '@/api/http'

const tenant = ref(auth.tenant ?? '')
const email = ref('')
const sent = ref(false)
const busy = ref(false)

async function submit() {
  busy.value = true
  try {
    auth.setTenant(tenant.value.trim() || null)
    await http.post('/auth/forgot-password', { tenant: tenant.value.trim() || null, email: email.value.trim() })
  } catch { /* the response never reveals whether the account exists */ } finally {
    sent.value = true
    busy.value = false
  }
}
</script>

<template>
  <div>
    <h1 class="text-2xl font-semibold">{{ $t('auth.forgotPassword') }}</h1>
    <p class="mt-1 text-surface-500">{{ $t('auth.forgotHint') }}</p>
    <Message v-if="sent" severity="success" class="mt-5" :closable="false">{{ $t('auth.resetSent') }}</Message>
    <form v-else class="mt-6 space-y-4" @submit.prevent="submit">
      <div>
        <label for="tenant" class="mb-1 block text-sm font-medium">{{ $t('auth.organization') }}</label>
        <InputText id="tenant" v-model="tenant" fluid dir="ltr" />
      </div>
      <div>
        <label for="email" class="mb-1 block text-sm font-medium">{{ $t('fields.email') }}</label>
        <InputText id="email" v-model="email" type="email" required fluid dir="ltr" />
      </div>
      <Button type="submit" :label="$t('auth.sendResetLink')" :loading="busy" fluid />
    </form>
    <RouterLink to="/login" class="mt-6 inline-block text-sm text-primary-600 hover:underline"><i class="pi pi-arrow-left me-1 text-xs" />{{ $t('auth.backToSignIn') }}</RouterLink>
  </div>
</template>
