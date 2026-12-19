import { useEffect, useState } from 'react'
import { HubConnectionState } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { createRealtimeConnection } from '@/services/signalr/realtime'
import { getRealtimeAccessToken } from '@/features/auth/services/session'
import { messageKeys } from './useMessaging'
import type { DirectMessage } from '../types'
import { upsertRealtimeDirectMessage, type DirectMessageHistoryCache } from '../utils/realtimeCache'

type RealtimeEvent = {
  eventType?: string
  occurredAtUtc?: string
  scopeType?: string
  scopeId?: string
  payload?: Record<string, unknown>
}
type RealtimeEnvelope = { event?: RealtimeEvent }
export type RealtimeStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

const normalizeId = (id: string) => id.replaceAll('-', '').toLowerCase()
const asString = (value: unknown) => typeof value === 'string' ? value : null

export function useConversationRealtime(conversationId: string, enabled: boolean): RealtimeStatus {
  const client = useQueryClient()
  const [status, setStatus] = useState<RealtimeStatus>('disconnected')

  useEffect(() => {
    if (!enabled || !conversationId) { setStatus('disconnected'); return }
    let active = true
    let subscribed = false
    let retryTimer: number | undefined
    let retryDelay = 1000
    const connection = createRealtimeConnection({ getAccessToken: getRealtimeAccessToken })
    const eventNames = ['DirectMessageCreated', 'DirectMessageUpdated', 'DirectMessageDeleted', 'DirectReadStateUpdated', 'GroupMessageReceived', 'GroupMessageUpdated', 'GroupMessageDeleted', 'GroupReadStateChanged', 'GroupConversationRenamed', 'GroupMemberAdded', 'GroupMemberRemoved', 'GroupMemberLeft', 'GroupMemberRoleChanged']
    const handleEvent = (raw: unknown) => {
      if (!raw || typeof raw !== 'object') return
      const event = (raw as RealtimeEnvelope).event
      if (!event || event.scopeType?.toUpperCase() !== 'DIRECT_CONVERSATION') return
      const eventConversationId = asString(event.payload?.conversationId) ?? event.scopeId
      if (!eventConversationId || normalizeId(eventConversationId) !== normalizeId(conversationId)) return
      const eventType = event.eventType ?? ''
      const payload = event.payload ?? {}
      const messageId = asString(payload.messageId) ?? asString(payload.id)
      const historyKey = messageKeys.history(conversationId)
      const history = client.getQueryData<DirectMessageHistoryCache>(historyKey)
      if (eventType === 'DirectMessageCreated' || eventType === 'GroupMessageReceived') {
        const id = asString(payload.id) ?? messageId
        const senderId = asString(payload.senderId)
        const senderUsername = asString(payload.senderUsername)
        const senderName = asString(payload.senderName)
        const createdAt = asString(payload.createdAt) ?? event.occurredAtUtc
        const content = payload.content
        if (history && id && senderId && senderUsername && createdAt
          && (content === null || typeof content === 'string')) {
          const message: DirectMessage = {
            id, conversationId, senderId, senderUsername, senderName,
            content: content as string | null, createdAt, updatedAt: null, deletedAt: null,
          }
          client.setQueryData<DirectMessageHistoryCache>(historyKey, old =>
            upsertRealtimeDirectMessage(old, message))
        }
      } else if (eventType === 'DirectMessageUpdated' || eventType === 'GroupMessageUpdated') {
        const content = payload.content
        if (history && messageId && (content === null || typeof content === 'string')) {
          client.setQueryData<DirectMessageHistoryCache>(historyKey, old => old ? {
            ...old,
            pages: old.pages.map(page => ({
              ...page,
              items: page.items.map(message => message.id === messageId
                ? { ...message, content: content as string | null, updatedAt: event.occurredAtUtc ?? message.updatedAt }
                : message),
            })),
          } : old)
        }
      } else if (eventType === 'DirectMessageDeleted' || eventType === 'GroupMessageDeleted') {
        if (history && messageId) {
          client.setQueryData<DirectMessageHistoryCache>(historyKey, old => old ? {
            ...old,
            pages: old.pages.map(page => ({
              ...page,
              items: page.items.map(message => message.id === messageId
                ? { ...message, content: null, deletedAt: event.occurredAtUtc ?? new Date().toISOString() }
                : message),
            })),
          } : old)
        }
      }
      if (eventType === 'GroupConversationRenamed' || eventType === 'GroupMemberAdded'
        || eventType === 'GroupMemberRemoved' || eventType === 'GroupMemberLeft'
        || eventType === 'GroupMemberRoleChanged') {
        void client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })
        void client.invalidateQueries({ queryKey: [...messageKeys.conversation(conversationId), 'group-details'] })
      }
    }
    for (const name of eventNames) connection.on(name, handleEvent)
    const onRevoked = () => { void connection.stop() }
    connection.on('AuthenticationRevoked', onRevoked)
    const subscribe = async () => {
      if (!active || connection.state !== HubConnectionState.Connected) return
      try {
        subscribed = await connection.invoke<boolean>('SubscribeResource', 'DIRECT_CONVERSATION', conversationId)
        if (active) setStatus(subscribed ? 'connected' : 'disconnected')
        if (!subscribed) void client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })
      } catch { subscribed = false; if (active) setStatus('disconnected') }
    }
    const scheduleRestart = () => {
      if (!active || retryTimer !== undefined) return
      retryTimer = window.setTimeout(() => {
        retryTimer = undefined
        if (!active) return
        if (connection.state === HubConnectionState.Disconnected) {
          void connection.start().then(() => {
            if (!active) return
            retryDelay = 1000
            void client.invalidateQueries({ queryKey: messageKeys.conversations() })
            void client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })
            void client.invalidateQueries({ queryKey: [...messageKeys.conversation(conversationId), 'group-details'] })
            void subscribe()
          }).catch(scheduleRestart)
        } else scheduleRestart()
      }, retryDelay)
      retryDelay = Math.min(retryDelay * 2, 30_000)
    }
    connection.onreconnecting(() => { if (active) { subscribed = false; setStatus('reconnecting') } })
    connection.onreconnected(() => { if (active) { void client.invalidateQueries({ queryKey: messageKeys.conversations() }); void client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) }); void client.invalidateQueries({ queryKey: [...messageKeys.conversation(conversationId), 'group-details'] }); void subscribe() } })
    connection.onclose(() => { if (active) { subscribed = false; setStatus('disconnected'); scheduleRestart() } })
    setStatus('connecting')
    void (async () => {
      try {
        if (!active || !await getRealtimeAccessToken()) { if (active) setStatus('disconnected'); return }
        await connection.start()
        if (!active) return
        void client.invalidateQueries({ queryKey: messageKeys.conversations() })
        void client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })
        void client.invalidateQueries({ queryKey: [...messageKeys.conversation(conversationId), 'group-details'] })
        await subscribe()
      } catch { if (active) { setStatus('disconnected'); scheduleRestart() } }
    })()
    return () => {
      active = false
      if (retryTimer !== undefined) window.clearTimeout(retryTimer)
      for (const name of eventNames) connection.off(name, handleEvent)
      connection.off('AuthenticationRevoked', onRevoked)
      if (subscribed && connection.state === HubConnectionState.Connected)
        void connection.invoke('UnsubscribeResource', 'DIRECT_CONVERSATION', conversationId).catch(() => undefined)
      void connection.stop()
    }
  }, [client, conversationId, enabled])

  return status
}
