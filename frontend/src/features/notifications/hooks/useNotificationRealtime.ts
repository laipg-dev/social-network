import { useEffect } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { createRealtimeConnection } from '@/services/signalr/realtime'
import { getRealtimeAccessToken } from '@/features/auth/services/session'
import { notificationKeys } from './useNotifications'

type NotificationEvent = {
  eventId?: string
  eventType?: string
  version?: number
  occurredAtUtc?: string
  scopeType?: string
  scopeId?: string
  payload?: Record<string, unknown>
}

type NotificationEnvelope = { event?: NotificationEvent; eventId?: string }

function parseNotificationEvent(raw: unknown, expectedType: string, userId: string): NotificationEvent | null {
  if (!raw || typeof raw !== 'object') return null
  const envelope = raw as NotificationEnvelope
  const event = envelope.event
  if (!event || typeof event !== 'object' || !event.payload || typeof event.payload !== 'object') return null
  if (event.eventType !== expectedType || event.version !== 1) return null
  const scopeType = event.scopeType?.toUpperCase()
  if (scopeType === 'USER') {
    if (event.scopeId?.replaceAll('-', '').toLowerCase() !== userId.replaceAll('-', '').toLowerCase()) return null
  } else return null
  if (typeof (event.eventId ?? envelope.eventId) !== 'string') return null
  return event
}

/** Uses the authenticated user's existing hub endpoint; notifications are user-routed and need no resource subscription. */
export function useNotificationRealtime(userId: string | undefined) {
  const client = useQueryClient()

  useEffect(() => {
    if (!userId) return
    let active = true
    let retryTimer: number | undefined
    let retryDelay = 1000
    const connection = createRealtimeConnection({ getAccessToken: getRealtimeAccessToken })
    const handledEventIds = new Set<string>()
    const syncAll = () => {
      void client.invalidateQueries({ queryKey: notificationKeys.all })
      void client.invalidateQueries({ queryKey: notificationKeys.unread })
    }
    const syncEvent = (event: NotificationEvent) => {
      const payload = event.payload
      if (typeof payload?.notificationId !== 'string' || !payload.notificationId) return
      if (event.eventType === 'NotificationCreated' && typeof payload.type !== 'string') return
      syncAll()
    }
    const handleOutboxEvent = (expectedType: string) => (raw: unknown) => {
      const event = parseNotificationEvent(raw, expectedType, userId)
      if (!event) return
      const eventId = event.eventId ?? (raw as NotificationEnvelope).eventId!
      if (handledEventIds.has(eventId)) return
      handledEventIds.add(eventId)
      if (handledEventIds.size > 500) handledEventIds.delete(handledEventIds.values().next().value!)
      syncEvent(event)
    }
    const onCreated = handleOutboxEvent('NotificationCreated')
    const handleOutboxCountChanged = handleOutboxEvent('UnreadNotificationCountChanged')
    const onCountChanged = (raw: unknown) => {
      handleOutboxCountChanged(raw)
      // MarkRead/Delete use a direct event with an absolute count instead of the outbox envelope.
      if (raw && typeof raw === 'object' && typeof (raw as { unreadCount?: unknown }).unreadCount === 'number') syncAll()
    }
    // Read and delete events currently use direct user delivery (not the outbox envelope).
    const onRead = (raw: unknown) => {
      if (!raw || typeof raw !== 'object') return
      const data = raw as { notificationId?: unknown; all?: unknown }
      if (data.all === true || typeof data.notificationId === 'string') syncAll()
    }
    const onDeleted = (raw: unknown) => {
      if (!raw || typeof raw !== 'object' || typeof (raw as { notificationId?: unknown }).notificationId !== 'string') return
      syncAll()
    }
    const onRevoked = () => { void connection.stop() }
    const scheduleRestart = () => {
      if (!active || retryTimer !== undefined) return
      retryTimer = window.setTimeout(() => {
        retryTimer = undefined
        if (!active) return
        if (connection.state === 'Disconnected') {
          void connection.start().then(() => {
            if (!active) return
            retryDelay = 1000
            syncAll()
          }).catch(scheduleRestart)
        } else scheduleRestart()
      }, retryDelay)
      retryDelay = Math.min(retryDelay * 2, 30_000)
    }
    connection.on('NotificationCreated', onCreated)
    connection.on('UnreadNotificationCountChanged', onCountChanged)
    connection.on('NotificationRead', onRead)
    connection.on('NotificationDeleted', onDeleted)
    connection.on('AuthenticationRevoked', onRevoked)
    connection.onreconnected(() => { if (active) { retryDelay = 1000; syncAll() } })
    connection.onclose(() => { if (active) scheduleRestart() })
    void (async () => {
      try {
        if (!active || !await getRealtimeAccessToken()) return
        await connection.start()
      } catch {
        // REST queries remain authoritative and usable when realtime is unavailable.
        if (active) scheduleRestart()
      }
    })()
    return () => {
      active = false
      if (retryTimer !== undefined) window.clearTimeout(retryTimer)
      connection.off('NotificationCreated', onCreated)
      connection.off('UnreadNotificationCountChanged', onCountChanged)
      connection.off('NotificationRead', onRead)
      connection.off('NotificationDeleted', onDeleted)
      connection.off('AuthenticationRevoked', onRevoked)
      void connection.stop()
    }
  }, [client, userId])
}
