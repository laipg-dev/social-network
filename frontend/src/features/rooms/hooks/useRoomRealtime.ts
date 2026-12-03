import { useEffect, useState } from 'react'
import { HubConnectionState } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { createRealtimeConnection } from '@/services/signalr/realtime'
import { getRealtimeAccessToken } from '@/features/auth/services/session'
import { roomKeys } from './useRooms'
import type { RoomMessage } from '../types'

type RoomEvent = {
  eventId?: string
  eventType?: string
  version?: number
  occurredAtUtc?: string
  scopeType?: string
  scopeId?: string
  payload?: Record<string, unknown>
}

type RoomEventEnvelope = { event?: RoomEvent; eventId?: string }
type ConnectionStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

const asString = (value: unknown) => typeof value === 'string' ? value : null

function readRoomEvent(value: unknown): RoomEvent | null {
  if (!value || typeof value !== 'object') return null
  const envelope = value as RoomEventEnvelope
  const event = envelope.event
  if (!event || typeof event !== 'object' || !event.payload || typeof event.payload !== 'object') return null
  if (event.scopeType?.toUpperCase() !== 'ROOM' || !event.scopeId) return null
  return event
}

export function useRoomRealtime(roomId: string, enabled: boolean) {
  const client = useQueryClient()
  const [status, setStatus] = useState<ConnectionStatus>('disconnected')

  useEffect(() => {
    if (!enabled || !roomId) { setStatus('disconnected'); return }
    let active = true
    let subscribed = false
    let retryTimer: number | undefined
    let retryDelay = 1000
    const handledEventIds = new Set<string>()
    const connection = createRealtimeConnection({ getAccessToken: getRealtimeAccessToken })
    const invalidateMessages = () => void client.invalidateQueries({ queryKey: roomKeys.messages(roomId) })
    const invalidateRelated = () => void Promise.all([
      client.invalidateQueries({ queryKey: roomKeys.messages(roomId) }),
      client.invalidateQueries({ queryKey: roomKeys.pins(roomId) }),
      client.invalidateQueries({ queryKey: roomKeys.unread(roomId) }),
    ])
    const onMessageCreated = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (event?.scopeId?.replaceAll('-', '').toLowerCase() === roomId.replaceAll('-', '').toLowerCase()) invalidateRelated()
    }
    const onMessageUpdated = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (!event || event.scopeId?.replaceAll('-', '').toLowerCase() !== roomId.replaceAll('-', '').toLowerCase()) return
      const id = asString(event.payload?.id)
      const content = asString(event.payload?.content)
      if (!id || content === null) { invalidateMessages(); return }
      let found = false
      client.setQueryData<{ pages: Array<{ items: RoomMessage[]; nextCursor: string | null }>; pageParams: unknown[] }>(roomKeys.messages(roomId), old => {
        if (!old) return old
        const pages = old.pages.map(page => ({ ...page, items: page.items.map(message => {
          if (message.id !== id) return message
          const incomingAt = event.occurredAtUtc ? Date.parse(event.occurredAtUtc) : Number.NaN
          const currentAt = Date.parse(message.updatedAt ?? message.createdAt)
          if (Number.isFinite(incomingAt) && Number.isFinite(currentAt) && incomingAt < currentAt) return message
          found = true
          return { ...message, content, updatedAt: event.occurredAtUtc ?? message.updatedAt }
        }) }))
        return found ? { ...old, pages } : old
      })
      if (!found) invalidateMessages()
    }
    const onMessageDeleted = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (!event || event.scopeId?.replaceAll('-', '').toLowerCase() !== roomId.replaceAll('-', '').toLowerCase()) return
      const id = asString(event.payload?.id)
      if (!id) { invalidateRelated(); return }
      client.setQueryData<{ pages: Array<{ items: RoomMessage[]; nextCursor: string | null }>; pageParams: unknown[] }>(roomKeys.messages(roomId), old => old && ({ ...old, pages: old.pages.map(page => ({ ...page, items: page.items.filter(message => message.id !== id) })) }))
      void Promise.all([client.invalidateQueries({ queryKey: roomKeys.pins(roomId) }), client.invalidateQueries({ queryKey: roomKeys.unread(roomId) })])
    }
    const onReactionUpdated = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (event?.scopeId?.replaceAll('-', '').toLowerCase() === roomId.replaceAll('-', '').toLowerCase()) invalidateMessages()
    }
    const onPinChanged = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (event?.scopeId?.replaceAll('-', '').toLowerCase() === roomId.replaceAll('-', '').toLowerCase()) void Promise.all([client.invalidateQueries({ queryKey: roomKeys.pins(roomId) }), client.invalidateQueries({ queryKey: roomKeys.messages(roomId) })])
    }
    const onReadStateUpdated = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (event?.scopeId?.replaceAll('-', '').toLowerCase() === roomId.replaceAll('-', '').toLowerCase()) void client.invalidateQueries({ queryKey: roomKeys.unread(roomId) })
    }
    const handleEvent = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (!event || event.scopeId?.replaceAll('-', '').toLowerCase() !== roomId.replaceAll('-', '').toLowerCase()) return
      const rawEnvelope = raw as RoomEventEnvelope
      const eventId = event.eventId ?? rawEnvelope.eventId
      if (eventId) {
        if (handledEventIds.has(eventId)) return
        handledEventIds.add(eventId)
        if (handledEventIds.size > 500) handledEventIds.delete(handledEventIds.values().next().value!)
      }
      switch (event.eventType) {
        case 'MessageCreated': onMessageCreated(raw); break
        case 'MessageUpdated': onMessageUpdated(raw); break
        case 'MessageDeleted': onMessageDeleted(raw); break
        case 'ReactionUpdated': onReactionUpdated(raw); break
        case 'MessagePinned': case 'MessageUnpinned': onPinChanged(raw); break
        case 'RoomReadStateUpdated': onReadStateUpdated(raw); break
        default: break
      }
    }
    const events = ['MessageCreated', 'MessageUpdated', 'MessageDeleted', 'ReactionUpdated', 'MessagePinned', 'MessageUnpinned', 'RoomReadStateUpdated']
    for (const name of events) connection.on(name, handleEvent)
    connection.on('AuthenticationRevoked', () => { void connection.stop() })
    const subscribe = async () => {
      if (!active || connection.state !== HubConnectionState.Connected) return
      try {
        subscribed = await connection.invoke<boolean>('SubscribeResource', 'ROOM', roomId)
        if (!subscribed) invalidateRelated()
      } catch { subscribed = false; invalidateRelated() }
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
            setStatus('connected')
            invalidateRelated()
            void subscribe()
          }).catch(scheduleRestart)
        } else scheduleRestart()
      }, retryDelay)
      retryDelay = Math.min(retryDelay * 2, 30_000)
    }
    connection.onreconnecting(() => { if (active) { subscribed = false; setStatus('reconnecting') } })
    connection.onreconnected(() => { if (active) { setStatus('connected'); void subscribe() } })
    connection.onclose(() => { if (active) { subscribed = false; setStatus('disconnected'); scheduleRestart() } })
    setStatus('connecting')
    void (async () => {
      try {
        if (!active || !await getRealtimeAccessToken()) { if (active) setStatus('disconnected'); return }
        await connection.start()
        if (!active) return
        setStatus('connected')
        await subscribe()
      } catch { if (active) { setStatus('disconnected'); scheduleRestart() } }
    })()
    return () => {
      active = false
      if (retryTimer !== undefined) window.clearTimeout(retryTimer)
      for (const name of events) connection.off(name, handleEvent)
      if (subscribed && connection.state === HubConnectionState.Connected) void connection.invoke('UnsubscribeResource', 'ROOM', roomId).catch(() => undefined)
      void connection.stop()
    }
  }, [client, enabled, roomId])

  return status
}
