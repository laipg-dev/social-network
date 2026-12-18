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
