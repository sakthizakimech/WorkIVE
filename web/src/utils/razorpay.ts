import { http } from '@/api/http'
import { useSession } from '@/stores/session'

interface Order { orderId: string; amount: number; currency: string; keyId: string; invoiceNumber: string }
interface Success { razorpay_payment_id: string; razorpay_order_id: string; razorpay_signature: string }
interface Failure { error?: { description?: string } }
interface Checkout { open(): void; on(event: 'payment.failed', handler: (r: Failure) => void): void }
declare global {
  interface Window { Razorpay?: new (options: Record<string, unknown>) => Checkout }
}

const SCRIPT = 'https://checkout.razorpay.com/v1/checkout.js'
let loading: Promise<void> | null = null
/** Loaded on the first payment only, so that no other page talks to Razorpay. */
function loadScript(): Promise<void> {
  if (window.Razorpay) return Promise.resolve()
  loading ??= new Promise((resolve, reject) => {
    const s = Object.assign(document.createElement('script'), { src: SCRIPT, async: true })
    s.onload = () => resolve()
    s.onerror = () => { loading = null; s.remove(); reject(new Error('errors.payment_window_unavailable')) }
    document.head.appendChild(s)
  })
  return loading
}

/**
 * Pays an open invoice in the Razorpay window. The server creates the order and decides whether the payment is genuine.
 * Resolves to 'dismissed' when the window is closed without paying; a payment that failed before that is reported as an error.
 */
export async function payInvoice(invoiceId: string): Promise<'paid' | 'dismissed'> {
  const [order] = await Promise.all([http.post<Order>(`/tenant/invoices/${invoiceId}/razorpay/order`), loadScript()])
  const me = useSession().me
  const result = await new Promise<Success | null>((resolve, reject) => {
    let failure: string | null = null
    const checkout = new window.Razorpay!({
      key: order.keyId, order_id: order.orderId, amount: order.amount, currency: order.currency, name: 'Workive', description: order.invoiceNumber,
      prefill: { name: me?.displayName, email: me?.email },
      handler: (r: Success) => resolve(r),
      modal: { ondismiss: () => (failure === null ? resolve(null) : reject(new Error(failure))) }
    })
    // Razorpay lets the customer try again in the same window, so a failure counts only once they close it.
    checkout.on('payment.failed', r => { failure = r.error?.description || 'errors.payment_failed_online' })
    checkout.open()
  })
  if (!result) return 'dismissed'
  await http.post(`/tenant/invoices/${invoiceId}/razorpay/verify`, { razorpayOrderId: result.razorpay_order_id, razorpayPaymentId: result.razorpay_payment_id, razorpaySignature: result.razorpay_signature })
  return 'paid'
}
