/**
 * Minimal OpenID Connect popup (implicit id_token) for Google and Microsoft sign-in.
 * The API validates the id_token against the provider's keys and the configured client id.
 */
const PROVIDERS = {
  Google: { authorize: 'https://accounts.google.com/o/oauth2/v2/auth', clientId: import.meta.env.VITE_GOOGLE_CLIENT_ID as string | undefined },
  Microsoft: { authorize: 'https://login.microsoftonline.com/common/oauth2/v2.0/authorize', clientId: import.meta.env.VITE_MICROSOFT_CLIENT_ID as string | undefined }
} as const
export type SsoProvider = keyof typeof PROVIDERS

export const enabledProviders = () => (Object.keys(PROVIDERS) as SsoProvider[]).filter(p => !!PROVIDERS[p].clientId)

export function signInWithPopup(provider: SsoProvider): Promise<string> {
  const cfg = PROVIDERS[provider]
  const nonce = crypto.randomUUID()
  const state = crypto.randomUUID()
  const params = new URLSearchParams({
    client_id: cfg.clientId!, response_type: 'id_token', response_mode: 'fragment', scope: 'openid email profile',
    redirect_uri: `${location.origin}/auth-callback.html`, nonce, state, prompt: 'select_account'
  })
  const popup = window.open(`${cfg.authorize}?${params}`, 'hcm-sso', 'width=480,height=640')
  return new Promise((resolve, reject) => {
    const timer = setInterval(() => { if (popup?.closed) { clearInterval(timer); window.removeEventListener('message', onMessage); reject(new Error('cancelled')) } }, 500)
    function onMessage(e: MessageEvent) {
      if (e.origin !== location.origin || e.data?.type !== 'hcm-sso') return
      clearInterval(timer)
      window.removeEventListener('message', onMessage)
      const hash = new URLSearchParams(String(e.data.hash).replace(/^#/, ''))
      if (hash.get('state') !== state) return reject(new Error('state_mismatch'))
      const token = hash.get('id_token')
      token ? resolve(token) : reject(new Error(hash.get('error_description') ?? hash.get('error') ?? 'sso_failed'))
    }
    window.addEventListener('message', onMessage)
  })
}
