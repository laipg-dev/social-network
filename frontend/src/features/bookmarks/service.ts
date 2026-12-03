import { apiClient } from '@/services/api/client'
import type { FeedPage } from '@/features/feed/types'

export const bookmarkService = {
  page: (page: number) => apiClient.get<FeedPage>('/api/bookmarks', { params: { page, pageSize: 20 } }).then(r => r.data),
  status: (postId: string) => apiClient.get<boolean>(`/api/posts/${encodeURIComponent(postId)}/bookmark`).then(r => r.data),
  save: (postId: string) => apiClient.put<boolean>(`/api/posts/${encodeURIComponent(postId)}/bookmark`).then(r => r.data),
  remove: (postId: string) => apiClient.delete<boolean>(`/api/posts/${encodeURIComponent(postId)}/bookmark`).then(r => r.data),
}
