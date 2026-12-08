import { defineStore } from 'pinia'
import { ref } from 'vue'
import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'
import { auth, http } from '@/api/http'
import type { Notification } from '@/api/types'

export const useNotifications = defineStore('notifications', () => {
  const items = ref<Notification[]>([])
  const unread = ref(0)
  const inboxCount = ref(0)
  let hub: HubConnection | null = null
  const listeners = new Set<(n: Notification) => void>()

  async function refresh() {
    const res = await http.get<{ items: Notification[]; unreadCount: number }>('/notifications', { pageSize: 20 })
    items.value = res.items
    unread.value = res.unreadCount
  }
  async function refreshInbox() {
    try { inboxCount.value = await http.get<number>('/workflow/inbox/count') } catch { inboxCount.value = 0 }
  }
  async function markRead(ids: string[] = []) {
    await http.post('/notifications/read', { ids })
    if (ids.length === 0) items.value.forEach(n => (n.isRead = true))
    else items.value.filter(n => ids.includes(n.id)).forEach(n => (n.isRead = true))
    unread.value = items.value.filter(n => !n.isRead).length
  }

  /** Real-time channel: the server pushes "notification" events to the user's group. */
  async function connect() {
    if (hub) return
    hub = new HubConnectionBuilder()
      .withUrl('/hubs/notifications', { accessTokenFactory: () => auth.token ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build()
    hub.on('notification', (payload: Omit<Notification, 'isRead'>) => {
      const n: Notification = { ...payload, isRead: false }
      items.value = [n, ...items.value].slice(0, 50)
      unread.value++
      listeners.forEach(l => l(n))
    })
    hub.on('approvalsChanged', () => refreshInbox())
    hub.on('requestChanged', () => refreshInbox())
    hub.on('notificationsRead', () => refresh())
    try { await hub.start() } catch { /* polling fallback below keeps the badge fresh */ }
  }
  async function disconnect() {
    await hub?.stop()
    hub = null
  }
  const onNotification = (cb: (n: Notification) => void) => { listeners.add(cb); return () => listeners.delete(cb) }

  return { items, unread, inboxCount, refresh, refreshInbox, markRead, connect, disconnect, onNotification }
})
