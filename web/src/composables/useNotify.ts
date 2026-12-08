import { useToast } from 'primevue/usetoast'
import { useConfirm } from 'primevue/useconfirm'
import { useI18n } from 'vue-i18n'
import { ApiError } from '@/api/http'

/** Toasts, confirmations and uniform API error reporting. */
export function useNotify() {
  const toast = useToast()
  const confirm = useConfirm()
  const { t, te } = useI18n()

  const success = (summary: string, detail?: string) => toast.add({ severity: 'success', summary: te(summary) ? t(summary) : summary, detail, life: 3500 })
  const info = (summary: string, detail?: string) => toast.add({ severity: 'info', summary: te(summary) ? t(summary) : summary, detail, life: 4000 })

  function error(e: unknown) {
    if (e instanceof ApiError) {
      const codeKey = e.code ? `errors.${e.code}` : ''
      const summary = e.status === 422 || e.status === 409 ? t('errors.cannotComplete') : e.status === 403 ? t('errors.forbidden') : t('errors.failed')
      const detail = e.errors ? Object.values(e.errors).flat().join(' ') : codeKey && te(codeKey) ? t(codeKey) : e.message
      toast.add({ severity: e.status >= 500 ? 'error' : 'warn', summary, detail, life: 6000 })
    } else {
      const msg = e instanceof Error ? e.message : String(e)
      toast.add({ severity: 'error', summary: t('errors.failed'), detail: te(msg) ? t(msg) : msg, life: 6000 })
    }
  }

  /** Runs an action, toasting success or the error; returns undefined on failure. */
  async function attempt<T>(fn: () => Promise<T>, successMessage?: string): Promise<T | undefined> {
    try {
      const r = await fn()
      if (successMessage) success(successMessage)
      return r
    } catch (e) {
      error(e)
      return undefined
    }
  }

  const ask = (message: string, opts: { danger?: boolean; header?: string } = {}) =>
    new Promise<boolean>(resolve =>
      confirm.require({
        message: te(message) ? t(message) : message,
        header: opts.header ? t(opts.header) : t('common.confirm'),
        icon: opts.danger ? 'pi pi-exclamation-triangle' : 'pi pi-question-circle',
        rejectProps: { label: t('common.cancel'), severity: 'secondary', outlined: true },
        acceptProps: { label: t('common.yes'), severity: opts.danger ? 'danger' : 'primary' },
        accept: () => resolve(true),
        reject: () => resolve(false),
        onHide: () => resolve(false)
      })
    )

  return { success, info, error, attempt, ask, toast }
}
