import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { notificationService } from '../services/notificationService'
import type { NotificationItem, NotificationPage } from '../types'

export const notificationKeys = {
  all: ['notifications'] as const,
  page: (page: number) => ['notifications', 'page', page] as const,
  unread: ['notifications', 'unread-count'] as const,
}

export function useNotificationPage(page: number) {
  return useQuery({ queryKey: notificationKeys.page(page), queryFn: () => notificationService.list(page) })
}

export function useUnreadNotificationCount(enabled = true) {
  return useQuery({ queryKey: notificationKeys.unread, queryFn: notificationService.unreadCount, enabled, refetchOnWindowFocus: true })
}

function updateRead(item: NotificationItem): NotificationItem {
  return item.isRead ? item : { ...item, isRead: true, readAtUtc: new Date().toISOString() }
}

export function useNotificationActions() {
  const client = useQueryClient()
  const markRead = useMutation({
    mutationFn: notificationService.markRead,
    onSuccess: async (_result, id) => {
      let changed = false
      client.setQueriesData<NotificationPage>({ queryKey: notificationKeys.all }, page => {
        if (!page) return page
        const item = page.items.find(x => x.id === id)
        if (!item || item.isRead) return page
        changed = true
        return { ...page, items: page.items.map(x => x.id === id ? updateRead(x) : x), unreadCount: Math.max(0, page.unreadCount - 1) }
      })
      if (changed) client.setQueryData<{ unreadCount: number }>(notificationKeys.unread, old => old ? { unreadCount: Math.max(0, old.unreadCount - 1) } : old)
      await client.invalidateQueries({ queryKey: notificationKeys.all })
    },
  })
  const markAllRead = useMutation({ mutationFn: notificationService.markAllRead, onSuccess: async () => {
    client.setQueriesData<NotificationPage>({ queryKey: notificationKeys.all }, page => page ? { ...page, items: page.items.map(updateRead), unreadCount: 0 } : page)
    client.setQueryData(notificationKeys.unread, { unreadCount: 0 })
    await client.invalidateQueries({ queryKey: notificationKeys.all })
  } })
  const remove = useMutation({ mutationFn: notificationService.delete, onSuccess: async (_result, id) => {
    let removedUnread = false
    client.setQueriesData<NotificationPage>({ queryKey: notificationKeys.all }, page => {
      if (!page) return page
      const item = page.items.find(x => x.id === id)
      if (!item) return page
      removedUnread = !item.isRead
      return { ...page, items: page.items.filter(x => x.id !== id), totalCount: Math.max(0, page.totalCount - 1), unreadCount: Math.max(0, page.unreadCount - (removedUnread ? 1 : 0)) }
    })
    if (removedUnread) client.setQueryData<{ unreadCount: number }>(notificationKeys.unread, old => old ? { unreadCount: Math.max(0, old.unreadCount - 1) } : old)
    await client.invalidateQueries({ queryKey: notificationKeys.all })
  } })
  return { markRead, markAllRead, remove }
}
