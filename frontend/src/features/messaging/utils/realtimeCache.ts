import type { ConversationSummary, DirectMessage, DirectMessagePage } from '../types'

export type DirectMessageHistoryCache = {
  pages: DirectMessagePage[]
  pageParams: (string | null)[]
}

export function updateConversationForRealtimeMessage(
  summary: ConversationSummary,
  message: { content: string | null; createdAt: string | null; senderId: string | null },
  currentUserId: string,
  isViewingIncoming: boolean,
): ConversationSummary {
  const isOwnMessage = message.senderId?.toLowerCase() === currentUserId.toLowerCase()
  return {
    ...summary,
    lastMessage: message.content ?? summary.lastMessage,
    lastMessageAt: message.createdAt ?? summary.lastMessageAt,
    unreadCount: !message.senderId || isOwnMessage
      ? summary.unreadCount
      : isViewingIncoming ? 0 : summary.unreadCount + 1,
  }
}

export function markConversationAsRead(summary: ConversationSummary): ConversationSummary {
  return summary.unreadCount === 0 ? summary : { ...summary, unreadCount: 0 }
}

export function upsertRealtimeDirectMessage(
  cache: DirectMessageHistoryCache | undefined,
  message: DirectMessage,
): DirectMessageHistoryCache | undefined {
  if (!cache?.pages.length || cache.pages.some(page => page.items.some(item => item.id === message.id))) return cache
  const [first, ...remaining] = cache.pages
  const items = [...first.items, message].sort((a, b) =>
    Date.parse(b.createdAt) - Date.parse(a.createdAt) || b.id.localeCompare(a.id))
  return { ...cache, pages: [{ ...first, items }, ...remaining] }
}
