import type { RoomMessage, RoomMessagePage } from '../types'

export type RoomMessagePages = {
  pages: RoomMessagePage[]
  pageParams: unknown[]
}

export function upsertMessageInPages<T extends RoomMessagePages>(
  data: T | undefined,
  message: RoomMessage,
): T | undefined {
  if (!data?.pages.length) return data
  const pages = data.pages.map(page => ({
    ...page,
    items: page.items.filter(current => current.id !== message.id),
  }))
  const firstPage = pages[0]
  const items = [...firstPage.items, message].sort((left, right) => {
    const timeDifference = Date.parse(right.createdAt) - Date.parse(left.createdAt)
    if (Number.isFinite(timeDifference) && timeDifference !== 0) return timeDifference
    return right.id === left.id ? 0 : right.id > left.id ? 1 : -1
  })
  return { ...data, pages: [{ ...firstPage, items }, ...pages.slice(1)] }
}

export function removeMessageFromPages<T extends RoomMessagePages>(
  data: T | undefined,
  messageId: string,
): T | undefined {
  if (!data) return data
  let changed = false
  const pages = data.pages.map(page => {
    const items = page.items.filter(message => message.id !== messageId)
    changed ||= items.length !== page.items.length
    return items.length === page.items.length ? page : { ...page, items }
  })
  return changed ? { ...data, pages } : data
}

export function applyMessageReaction(message: RoomMessage, nextType: string | null): RoomMessage {
  const previousType = message.myReaction ?? null
  const normalizedNextType = nextType?.trim().toUpperCase() || null
  if (previousType === normalizedNextType) return message

  const reactions = { ...message.reactions }
  if (previousType) {
    const remaining = Math.max(0, (reactions[previousType] ?? 0) - 1)
    if (remaining === 0) delete reactions[previousType]
    else reactions[previousType] = remaining
  }
  if (normalizedNextType) reactions[normalizedNextType] = (reactions[normalizedNextType] ?? 0) + 1

  return { ...message, reactions, myReaction: normalizedNextType }
}

export function updateMessageReactionInPages<T extends RoomMessagePages>(
  data: T | undefined,
  messageId: string,
  nextType: string | null,
): T | undefined {
  if (!data) return data
  let changed = false
  const pages = data.pages.map(page => ({
    ...page,
    items: page.items.map(message => {
      if (message.id !== messageId) return message
      const updated = applyMessageReaction(message, nextType)
      changed ||= updated !== message
      return updated
    }),
  }))
  return changed ? { ...data, pages } : data
}

export function updateMessageReactionSnapshotInPages<T extends RoomMessagePages>(
  data: T | undefined,
  messageId: string,
  actorId: string,
  currentUserId: string | null,
  nextType: string | null,
  reactionCounts: Record<string, number>,
  pendingReaction?: { previousType: string | null; nextType: string | null },
): T | undefined {
  if (!data) return data
  let changed = false
  const isCurrentUser = currentUserId !== null
    && actorId.toLowerCase() === currentUserId.toLowerCase()
  const normalizedType = nextType?.trim().toUpperCase() || null
  const pendingMatchesEvent = pendingReaction !== undefined
    && isCurrentUser
    && pendingReaction.nextType === normalizedType
  const pages = data.pages.map(page => ({
    ...page,
    items: page.items.map(message => {
      if (message.id !== messageId) return message
      changed = true
      const reactions = { ...reactionCounts }
      if (pendingReaction && !pendingMatchesEvent) {
        adjustReactionCount(reactions, pendingReaction.previousType, -1)
        adjustReactionCount(reactions, pendingReaction.nextType, 1)
      }
      return {
        ...message,
        reactions,
        myReaction: pendingReaction && !pendingMatchesEvent
          ? pendingReaction.nextType
          : isCurrentUser ? normalizedType : message.myReaction,
      }
    }),
  }))
  return changed ? { ...data, pages } : data
}

function adjustReactionCount(counts: Record<string, number>, type: string | null, adjustment: number) {
  if (!type) return
  const count = (counts[type] ?? 0) + adjustment
  if (count > 0) counts[type] = count
  else delete counts[type]
}

export function isNewerReactionRevision(current: string | undefined, incoming: string): boolean {
  if (!/^\d+$/.test(incoming)) return false
  if (current === undefined) return true
  if (!/^\d+$/.test(current)) return true
  return BigInt(incoming) > BigInt(current)
}

export function replaceMessageInPages<T extends RoomMessagePages>(
  data: T | undefined,
  message: RoomMessage,
): T | undefined {
  if (!data) return data
  let changed = false
  const pages = data.pages.map(page => ({
    ...page,
    items: page.items.map(current => {
      if (current.id !== message.id) return current
      changed = true
      return message
    }),
  }))
  return changed ? { ...data, pages } : data
}
