import { useEffect, useState } from 'react'
import { HubConnectionState } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { createRealtimeConnection } from '@/services/signalr/realtime'
import { getRealtimeAccessToken } from '@/features/auth/services/session'
import { roomKeys } from './useRooms'
import { roomService } from '../services/roomService'
import type { RoomMessagePages } from '../utils/messageReactions'
import { isNewerReactionRevision, removeMessageFromPages, replaceMessageInPages, updateMessageReactionSnapshotInPages, upsertMessageInPages } from '../utils/messageReactions'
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

function readReactionCounts(value: unknown): Record<string, number> | null {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return null
  const counts: Record<string, number> = {}
  for (const [type, count] of Object.entries(value)) {
    if (typeof count !== 'number' || !Number.isInteger(count) || count < 0) return null
    counts[type] = count
  }
  return counts
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
}

function isReactionMutationVariables(value: unknown): value is { messageId: string; nextType: string | null } {
  return isRecord(value)
    && typeof value.messageId === 'string'
    && (value.nextType === null || typeof value.nextType === 'string')
}

function isReactionMutationContext(value: unknown): value is { hadCachedMessage: boolean; previousMyReaction: string | null } {
  return isRecord(value)
    && typeof value.hadCachedMessage === 'boolean'
    && (value.previousMyReaction === null || typeof value.previousMyReaction === 'string')
}

function readCreatedMessage(event: RoomEvent): RoomMessage | null {
  const payload = event.payload
  const id = asString(payload?.id)
  const senderId = asString(payload?.actorId) ?? asString(payload?.senderId)
  const createdAt = asString(payload?.createdAt) ?? asString(event.occurredAtUtc)
  const content = payload?.content
  const replyToMessageId = payload?.replyToMessageId
  const replyToContent = payload?.replyToContent
  const senderName = asString(payload?.senderName)
  const replyToSenderName = asString(payload?.replyToSenderName)
  const attachmentIds = payload?.attachmentIds
  const reactions = payload?.reactions
  if (!id || !senderId || !createdAt
    || !senderName?.trim()
    || (content !== null && typeof content !== 'string')
    || (replyToMessageId !== null && typeof replyToMessageId !== 'string')
    || (replyToContent !== null && typeof replyToContent !== 'string')
    || (typeof replyToMessageId === 'string' && !replyToSenderName?.trim())
    || !Array.isArray(attachmentIds)) return null
  const parsedAttachments = attachmentIds.filter((item): item is string => typeof item === 'string')
  if (parsedAttachments.length !== attachmentIds.length || !reactions || typeof reactions !== 'object' || Array.isArray(reactions)) return null
  const parsedReactions: Record<string, number> = {}
  for (const [type, count] of Object.entries(reactions)) {
    if (typeof count !== 'number') return null
    parsedReactions[type] = count
  }
  return {
    id,
    roomId: event.scopeId!,
    senderId,
    senderName,
    content,
    replyToMessageId,
    replyToContent,
    replyToSenderName,
    isAiBot: payload?.isAiBot === true,
    replyToHasAttachments: payload?.replyToHasAttachments === true,
    createdAt,
    updatedAt: asString(payload?.updatedAt),
    reactions: parsedReactions,
    attachmentIds: parsedAttachments,
    myReaction: null,
  }
}

export function useRoomRealtime(roomId: string, enabled: boolean, currentUserId: string | null) {
  const client = useQueryClient()
  const [status, setStatus] = useState<ConnectionStatus>('disconnected')
  const [aiTyping, setAiTyping] = useState(false)

  useEffect(() => {
    if (!enabled || !roomId) { setStatus('disconnected'); setAiTyping(false); return }
    let active = true
    let subscribed = false
    let retryTimer: number | undefined
    let retryDelay = 1000
    let reactionFetchVersion = 0
    const reactionFetchVersions = new Map<string, number>()
    const reactionRevisions = new Map<string, string>()
    const handledEventIds = new Set<string>()
    const connection = createRealtimeConnection({ getAccessToken: getRealtimeAccessToken })
    const invalidateMessages = () => void client.invalidateQueries({ queryKey: roomKeys.messages(roomId) })
    const updateUnreadCount = (update: (count: number) => number) => {
      const key = roomKeys.unread(roomId)
      if (client.getQueryData<number>(key) === undefined) {
        void client.invalidateQueries({ queryKey: key })
        return
      }
      void client.cancelQueries({ queryKey: key, exact: true }).then(() => {
        client.setQueryData<number>(key, old => old === undefined ? old : update(old))
      })
    }
    const markUnreadCountRead = () => {
      const key = roomKeys.unread(roomId)
      void client.cancelQueries({ queryKey: key, exact: true }).then(() => client.setQueryData(key, 0))
    }
    const invalidateRelated = () => void Promise.all([
      client.invalidateQueries({ queryKey: roomKeys.messages(roomId) }),
      client.invalidateQueries({ queryKey: roomKeys.pins(roomId) }),
      client.invalidateQueries({ queryKey: roomKeys.unread(roomId) }),
    ])
    const onMessageCreated = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (event?.scopeId?.replaceAll('-', '').toLowerCase() !== roomId.replaceAll('-', '').toLowerCase()) return
      const message = readCreatedMessage(event)
      const senderId = asString(event.payload?.actorId) ?? asString(event.payload?.senderId)
      if (message) {
        const key = roomKeys.messages(roomId)
        if (client.getQueryData<RoomMessagePages>(key))
          client.setQueryData<RoomMessagePages>(key, old => upsertMessageInPages(old, message))
        else invalidateMessages()
      } else {
        const messageId = asString(event.payload?.id)
        if (!messageId) { invalidateMessages(); return }
        void roomService.getMessage(roomId, messageId).then(created => {
          const key = roomKeys.messages(roomId)
          if (client.getQueryData<RoomMessagePages>(key))
            client.setQueryData<RoomMessagePages>(key, old => upsertMessageInPages(old, created))
          else invalidateMessages()
        }).catch(invalidateMessages)
      }
      if (senderId?.toLowerCase() !== currentUserId?.toLowerCase()) updateUnreadCount(count => count + 1)
    }
    const onMessageUpdated = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (!event || event.scopeId?.replaceAll('-', '').toLowerCase() !== roomId.replaceAll('-', '').toLowerCase()) return
      const id = asString(event.payload?.id)
      const content = asString(event.payload?.content)
      if (!id || content === null) { invalidateMessages(); return }
      let changed = false
      client.setQueryData<RoomMessagePages>(roomKeys.messages(roomId), old => {
        if (!old) return old
        const pages = old.pages.map(page => ({ ...page, items: page.items.map(message => {
          if (message.id === id) {
            const incomingAt = event.occurredAtUtc ? Date.parse(event.occurredAtUtc) : Number.NaN
            const currentAt = Date.parse(message.updatedAt ?? message.createdAt)
            if (Number.isFinite(incomingAt) && Number.isFinite(currentAt) && incomingAt < currentAt) return message
            changed = true
            return { ...message, content, updatedAt: event.occurredAtUtc ?? message.updatedAt }
          }
          if (message.replyToMessageId === id && message.replyToContent !== content) {
            changed = true
            return { ...message, replyToContent: content }
          }
          return message
        }) }))
        return changed ? { ...old, pages } : old
      })
    }
    const onMessageDeleted = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (!event || event.scopeId?.replaceAll('-', '').toLowerCase() !== roomId.replaceAll('-', '').toLowerCase()) return
      const id = asString(event.payload?.id)
      if (!id) { invalidateRelated(); return }
      client.setQueryData<RoomMessagePages>(roomKeys.messages(roomId), old => removeMessageFromPages(old, id))
      client.setQueryData<RoomMessagePages>(roomKeys.messages(roomId), old => {
        const remaining = removeMessageFromPages(old, id)
        return remaining ? {
          ...remaining,
          pages: remaining.pages.map(page => ({
            ...page,
            items: page.items.map(message => message.replyToMessageId === id
              ? { ...message, replyToContent: null, replyToSenderName: null, replyToHasAttachments: false }
              : message),
          })),
        } : remaining
      })
      void Promise.all([client.invalidateQueries({ queryKey: roomKeys.pins(roomId) }), client.invalidateQueries({ queryKey: roomKeys.unread(roomId) })])
    }
    const onReactionUpdated = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (event?.scopeId?.replaceAll('-', '').toLowerCase() !== roomId.replaceAll('-', '').toLowerCase()) return
      const messageId = asString(event.payload?.messageId)
      const actorId = asString(event.payload?.userId)
      const rawType = event.payload?.type
      if (!messageId || !actorId || (rawType !== null && typeof rawType !== 'string')) { invalidateMessages(); return }

      const type = typeof rawType === 'string' ? rawType.toUpperCase() : null
      const reactionCounts = readReactionCounts(event.payload?.reactions)
      const revision = asString(event.payload?.revision)
      if (reactionCounts && revision) {
        if (!isNewerReactionRevision(reactionRevisions.get(messageId), revision)) return
        reactionRevisions.set(messageId, revision)
        const cached = client.getQueryData<RoomMessagePages>(roomKeys.messages(roomId))
        if (!cached?.pages.some(page => page.items.some(message => message.id === messageId))) return
        const pendingReaction = client.getMutationCache()
          .findAll({ mutationKey: roomKeys.reactionMutation(roomId) })
          .find(mutation => {
            if (mutation.state.status !== 'pending' || !isReactionMutationVariables(mutation.state.variables)) return false
            return mutation.state.variables.messageId === messageId
          })
        const pendingVariables = pendingReaction && isReactionMutationVariables(pendingReaction.state.variables)
          ? pendingReaction.state.variables
          : null
        const pendingContext = pendingReaction && isReactionMutationContext(pendingReaction.state.context)
          ? pendingReaction.state.context
          : null
        const pendingLocalReaction = pendingVariables && pendingContext
          && pendingContext.hadCachedMessage === true
          ? {
            previousType: pendingContext.previousMyReaction,
            nextType: pendingVariables.nextType,
          }
          : undefined
        client.setQueryData<RoomMessagePages>(roomKeys.messages(roomId), old =>
          updateMessageReactionSnapshotInPages(old, messageId, actorId, currentUserId, type, reactionCounts, pendingLocalReaction))
        return
      }

      // Older outbox rows may predate aggregate snapshots. Refresh only the affected message.
      const version = ++reactionFetchVersion
      reactionFetchVersions.set(messageId, version)
      if (reactionFetchVersions.size > 500) reactionFetchVersions.delete(reactionFetchVersions.keys().next().value!)
      const cached = client.getQueryData<RoomMessagePages>(roomKeys.messages(roomId))
      if (!cached?.pages.some(page => page.items.some(message => message.id === messageId))) return
      void roomService.getMessage(roomId, messageId).then(message => {
        if (reactionFetchVersions.get(messageId) !== version) return
        client.setQueryData<RoomMessagePages>(roomKeys.messages(roomId), old =>
          replaceMessageInPages(old, message))
      }).catch(() => {
        if (reactionFetchVersions.get(messageId) === version) invalidateMessages()
      })
    }
    const onPinChanged = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (event?.scopeId?.replaceAll('-', '').toLowerCase() === roomId.replaceAll('-', '').toLowerCase()) void client.invalidateQueries({ queryKey: roomKeys.pins(roomId) })
    }
    const onReadStateUpdated = (raw: unknown) => {
      const event = readRoomEvent(raw)
      if (event?.scopeId?.replaceAll('-', '').toLowerCase() !== roomId.replaceAll('-', '').toLowerCase()) return
      const readerId = asString(event.payload?.userId)
      if (readerId?.toLowerCase() !== currentUserId?.toLowerCase()) return
      const readMessageId = asString(event.payload?.messageId)
      const latestId = client.getQueryData<RoomMessagePages>(roomKeys.messages(roomId))?.pages[0]?.items[0]?.id
      if (readMessageId && latestId === readMessageId) markUnreadCountRead()
      else void client.invalidateQueries({ queryKey: roomKeys.unread(roomId), exact: true })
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
        case 'AiTyping': setAiTyping(true); break
        case 'AiFinished': setAiTyping(false); break
        default: break
      }
    }
    const events = ['MessageCreated', 'MessageUpdated', 'MessageDeleted', 'ReactionUpdated', 'MessagePinned', 'MessageUnpinned', 'RoomReadStateUpdated', 'AiTyping', 'AiFinished']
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
    connection.onreconnecting(() => { if (active) { subscribed = false; setAiTyping(false); setStatus('reconnecting') } })
    connection.onreconnected(() => {
      if (!active) return
      setStatus('connected')
      void client.invalidateQueries({ queryKey: roomKeys.messages(roomId) })
      void subscribe()
    })
    connection.onclose(() => { if (active) { subscribed = false; setAiTyping(false); setStatus('disconnected'); scheduleRestart() } })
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
      setAiTyping(false)
      if (retryTimer !== undefined) window.clearTimeout(retryTimer)
      for (const name of events) connection.off(name, handleEvent)
      if (subscribed && connection.state === HubConnectionState.Connected) void connection.invoke('UnsubscribeResource', 'ROOM', roomId).catch(() => undefined)
      void connection.stop()
    }
  }, [client, currentUserId, enabled, roomId])

  return { status, aiTyping }
}
