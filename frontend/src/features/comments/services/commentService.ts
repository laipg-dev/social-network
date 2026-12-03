import { apiClient } from '@/services/api/client'
import type { Comment, CommentPage } from '../types'

export const COMMENT_PAGE_SIZE = 20

export const commentService = {
  getForPost: (postId: string, page: number) => apiClient.get<CommentPage>(`/api/posts/${postId}/comments`, { params: { page, pageSize: COMMENT_PAGE_SIZE } }).then(response => response.data),
  create: (postId: string, content: string) => apiClient.post<Comment>(`/api/posts/${postId}/comments`, { content, parentCommentId: null }).then(response => response.data),
  update: (id: string, content: string) => apiClient.put<Comment>(`/api/comments/${id}`, { content }).then(response => response.data),
  delete: (id: string) => apiClient.delete(`/api/comments/${id}`),
}
