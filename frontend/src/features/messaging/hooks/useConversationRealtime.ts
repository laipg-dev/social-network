import { useEffect, useState } from 'react'
import { HubConnectionState } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { createRealtimeConnection } from '@/services/signalr/realtime'
import { getRealtimeAccessToken } from '@/features/auth/services/session'
import { messageKeys } from './useMessaging'

type RealtimeEvent = {
  eventType?: string
  scopeType?: string
  scopeId?: string
  payload?: { conversationId?: string }
}
type RealtimeEnvelope = { event?: RealtimeEvent }
export type RealtimeStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

const normalizeId = (id: string) => id.replaceAll('-', '').toLowerCase()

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
      const eventConversationId = event.payload?.conversationId ?? event.scopeId
      if (!eventConversationId || normalizeId(eventConversationId) !== normalizeId(conversationId)) return
      // The event intentionally carries no full message DTO. Refetch this conversation's
      // cursor pages so an out-of-order or duplicate outbox event cannot corrupt history.
      void client.invalidateQueries({ queryKey: messageKeys.history(conversationId) })
      void client.invalidateQueries({ queryKey: messageKeys.conversations() })
      void client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })
      if (event.eventType?.startsWith('Group')) void client.invalidateQueries({ queryKey: [...messageKeys.conversation(conversationId), 'group-details'] })
    }
    for (const name of eventNames) connection.on(name, handleEvent)
    const onRevoked = () => { void connection.stop() }
    connection.on('AuthenticationRevoked', onRevoked)
    const subscribe = async () => {
      if (!active || connection.state !== HubConnectionState.Connected) return
      try {
        subscribed = await connection.invoke<boolean>('SubscribeResource', 'DIRECT_CONVERSATION', conversationId)
        if (active) setStatus(subscribed ? 'connected' : 'disconnected')
        if (!subscribed) {
          void client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })
        }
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
