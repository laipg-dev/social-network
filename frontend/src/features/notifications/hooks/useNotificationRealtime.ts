import { useEffect, useRef } from 'react'
import { useLocation } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { createRealtimeConnection } from '@/services/signalr/realtime'
import { getRealtimeAccessToken } from '@/features/auth/services/session'
import { notificationKeys } from './useNotifications'
import { messageKeys } from '@/features/messaging/hooks/useMessaging'
import { messagingService } from '@/features/messaging/services/messagingService'
import type { ConversationSummary } from '@/features/messaging/types'
import { markConversationAsRead, updateConversationForRealtimeMessage } from '@/features/messaging/utils/realtimeCache'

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
  const location = useLocation()
  const locationRef = useRef(location.pathname)
  locationRef.current = location.pathname

  useEffect(() => {
    if (!userId) return
    let active = true
    let retryTimer: number | undefined
    let retryDelay = 1000
    const readTimers = new Map<string, number>()
    const handledMessageIds = new Set<string>()
    const loadingConversationIds = new Set<string>()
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
    const updateConversation = (conversationId: string, update: (summary: ConversationSummary) => ConversationSummary) => {
      const normalizedId = conversationId.replaceAll('-', '').toLowerCase()
      let found = false
      client.setQueryData<ConversationSummary[]>(messageKeys.conversations(), old => {
        if (!old) return old
        const updated = old.map(item => {
          if (item.id.replaceAll('-', '').toLowerCase() !== normalizedId) return item
          found = true
          return update(item)
        })
        return updated.sort((a, b) => Date.parse(b.lastMessageAt ?? '') - Date.parse(a.lastMessageAt ?? ''))
      })
      client.setQueryData<ConversationSummary>(messageKeys.conversation(conversationId), old => old ? update(old) : old)
      if (!found && !loadingConversationIds.has(normalizedId)) {
        loadingConversationIds.add(normalizedId)
        void messagingService.get(conversationId).then(summary => {
          client.setQueryData<ConversationSummary[]>(messageKeys.conversations(), old => {
            if (!old) return old
            if (old.some(item => item.id.replaceAll('-', '').toLowerCase() === normalizedId)) return old
            return [...old, summary].sort((a, b) => Date.parse(b.lastMessageAt ?? '') - Date.parse(a.lastMessageAt ?? ''))
          })
          client.setQueryData(messageKeys.conversation(conversationId), summary)
        }).catch(() => {
          void client.invalidateQueries({ queryKey: messageKeys.conversations() })
        }).finally(() => loadingConversationIds.delete(normalizedId))
      }
    }
    const routeConversationId = () => {
      const [root, id, ...rest] = locationRef.current.split('/').filter(Boolean)
      if (root !== 'messages' || !id || rest.length) return null
      try { return decodeURIComponent(id) } catch { return id }
    }
    const markConversationRead = (conversationId: string) => {
      const key = conversationId.replaceAll('-', '').toLowerCase()
      const previousTimer = readTimers.get(key)
      if (previousTimer !== undefined) window.clearTimeout(previousTimer)
      readTimers.set(key, window.setTimeout(() => {
        readTimers.delete(key)
        void messagingService.markRead(conversationId).catch(() => {
          void client.invalidateQueries({ queryKey: messageKeys.conversations() })
          void client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })
        })
      }, 120))
    }
    const onConversationEvent = (raw: unknown) => {
      if (!raw || typeof raw !== 'object') return
      const event = (raw as NotificationEnvelope).event
      if (!event || event.scopeType?.toUpperCase() !== 'DIRECT_CONVERSATION' || !event.payload) return
      const payload = event.payload
      const conversationId = typeof payload.conversationId === 'string' ? payload.conversationId : event.scopeId
      if (!conversationId) return
      const senderId = typeof payload.senderId === 'string' ? payload.senderId : null
      const eventId = typeof event.eventId === 'string' ? event.eventId : null
      const messageId = typeof payload.messageId === 'string' ? payload.messageId : null
      if (event.eventType === 'DirectMessageCreated' || event.eventType === 'GroupMessageReceived') {
        const dedupeId = eventId ?? messageId
        if (dedupeId && handledMessageIds.has(dedupeId)) return
        if (dedupeId) {
          handledMessageIds.add(dedupeId)
          if (handledMessageIds.size > 500) handledMessageIds.delete(handledMessageIds.values().next().value!)
        }
        const activeConversation = routeConversationId()
        const viewingIncoming = senderId?.toLowerCase() !== userId.toLowerCase()
          && activeConversation?.replaceAll('-', '').toLowerCase() === conversationId.replaceAll('-', '').toLowerCase()
          && document.visibilityState === 'visible'
        const lastMessageAt = typeof payload.createdAt === 'string' ? payload.createdAt : event.occurredAtUtc ?? null
        const lastMessage = typeof payload.content === 'string' ? payload.content : null
        updateConversation(conversationId, summary => updateConversationForRealtimeMessage(
          summary,
          { content: lastMessage, createdAt: lastMessageAt, senderId },
          userId,
          viewingIncoming,
        ))
        if (viewingIncoming) markConversationRead(conversationId)
        return
      }
      if ((event.eventType === 'DirectReadStateUpdated' || event.eventType === 'GroupReadStateChanged')
        && senderId?.toLowerCase() === userId.toLowerCase()) {
        updateConversation(conversationId, markConversationAsRead)
      }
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
            void client.invalidateQueries({ queryKey: messageKeys.conversations() })
          }).catch(scheduleRestart)
        } else scheduleRestart()
      }, retryDelay)
      retryDelay = Math.min(retryDelay * 2, 30_000)
    }
    connection.on('NotificationCreated', onCreated)
    connection.on('UnreadNotificationCountChanged', onCountChanged)
    connection.on('NotificationRead', onRead)
    connection.on('NotificationDeleted', onDeleted)
    connection.on('DirectMessageCreated', onConversationEvent)
    connection.on('GroupMessageReceived', onConversationEvent)
    connection.on('DirectReadStateUpdated', onConversationEvent)
    connection.on('GroupReadStateChanged', onConversationEvent)
    connection.on('AuthenticationRevoked', onRevoked)
    connection.onreconnected(() => { if (active) { retryDelay = 1000; syncAll(); void client.invalidateQueries({ queryKey: messageKeys.conversations() }) } })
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
      connection.off('DirectMessageCreated', onConversationEvent)
      connection.off('GroupMessageReceived', onConversationEvent)
      connection.off('DirectReadStateUpdated', onConversationEvent)
      connection.off('GroupReadStateChanged', onConversationEvent)
      connection.off('AuthenticationRevoked', onRevoked)
      for (const timer of readTimers.values()) window.clearTimeout(timer)
      void connection.stop()
    }
  }, [client, userId])
}
