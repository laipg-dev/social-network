import { apiClient } from '@/services/api/client'
import type { NotificationPage, UnreadCount } from '../types'

export const NOTIFICATION_PAGE_SIZE = 20

export const notificationService = {
  list: (page: number) => apiClient.get<NotificationPage>('/api/notifications', { params: { page, pageSize: NOTIFICATION_PAGE_SIZE } }).then(r => r.data),
  unreadCount: () => apiClient.get<UnreadCount>('/api/notifications/unread-count').then(r => r.data),
  markRead: (id: string) => apiClient.patch<void>(`/api/notifications/${encodeURIComponent(id)}/read`),
  markAllRead: () => apiClient.patch<void>('/api/notifications/read-all'),
  delete: (id: string) => apiClient.delete<void>(`/api/notifications/${encodeURIComponent(id)}`),
}
