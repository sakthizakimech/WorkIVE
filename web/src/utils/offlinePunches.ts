import { http } from '@/api/http'

/** Punches captured while offline are queued locally and replayed (idempotent by clientId) when back online. */
export interface QueuedPunch {
  type: 'In' | 'Out'; source: 'Web' | 'Mobile'; latitude: number | null; longitude: number | null
  clientId: string; clientTimestampUtc: string; notes: string | null
}
const KEY = 'hcm.offlinePunches'

export const offlinePunches = {
  all(): QueuedPunch[] {
    try { return JSON.parse(localStorage.getItem(KEY) ?? '[]') } catch { return [] }
  },
  add(p: QueuedPunch) { localStorage.setItem(KEY, JSON.stringify([...this.all(), p])) },
  async sync(): Promise<number> {
    const queued = this.all()
    if (!queued.length || !navigator.onLine) return 0
    const results = await http.post<{ clientId: string; succeeded: boolean; error: string | null }[]>('/me/attendance/punch/sync', { punches: queued })
    // Keep only punches the server neither accepted nor rejected for good (transient failures).
    const done = new Set(results.filter(r => r.succeeded || r.error).map(r => r.clientId))
    localStorage.setItem(KEY, JSON.stringify(queued.filter(p => !done.has(p.clientId))))
    return results.filter(r => r.succeeded).length
  }
}
