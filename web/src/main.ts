import { createApp } from 'vue'
import { createPinia } from 'pinia'
import PrimeVue from 'primevue/config'
import Aura from '@primeuix/themes/aura'
import { definePreset } from '@primeuix/themes'
import ToastService from 'primevue/toastservice'
import ConfirmationService from 'primevue/confirmationservice'
import Tooltip from 'primevue/tooltip'
import 'primeicons/primeicons.css'
import './style.css'
import App from './App.vue'
import { router } from './router'
import { i18n } from './i18n'
import { registerServiceWorker } from './pwa'
import { installErrorReporting, reportError } from './utils/errorReporter'

const Workive = definePreset(Aura, {
  semantic: {
    primary: {
      50: '{indigo.50}', 100: '{indigo.100}', 200: '{indigo.200}', 300: '{indigo.300}', 400: '{indigo.400}', 500: '{indigo.500}',
      600: '{indigo.600}', 700: '{indigo.700}', 800: '{indigo.800}', 900: '{indigo.900}', 950: '{indigo.950}'
    }
  }
})

installErrorReporting()
const app = createApp(App)
app.use(createPinia())
app.use(i18n)
app.use(router)
app.use(PrimeVue, { theme: { preset: Workive, options: { darkModeSelector: '.app-dark', cssLayer: false } }, ripple: true })
app.use(ToastService)
app.use(ConfirmationService)
app.directive('tooltip', Tooltip)
// Never leave a blank page: an unexpected rendering error is logged and the user is told, instead of the app vanishing.
app.config.errorHandler = (error, _instance, info) => {
  console.error('Unhandled UI error', info, error)
  reportError(error, `vue:${info}`)
  const root = document.getElementById('app')
  if (root && !root.textContent?.trim()) {
    root.innerHTML = '<div style="font-family:system-ui,sans-serif;max-width:32rem;margin:15vh auto;padding:1.5rem;text-align:center">'
      + '<h1 style="font-size:1.25rem;font-weight:600;margin-bottom:.5rem">Something went wrong</h1>'
      + '<p style="color:#64748b;margin-bottom:1rem">The page could not be displayed. Reloading usually fixes this.</p>'
      + '<button onclick="location.reload()" style="background:#4f46e5;color:#fff;border:0;border-radius:.5rem;padding:.6rem 1.2rem;cursor:pointer">Reload</button></div>'
  }
}
app.mount('#app')
registerServiceWorker()
