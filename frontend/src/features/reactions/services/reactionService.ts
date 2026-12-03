import { apiClient } from '@/services/api/client'
import type { PostReactionSummary, ReactionType } from '../types'

export const reactionService = {
  getPost: (postId: string) => apiClient.get<PostReactionSummary>(`/api/posts/${postId}/reaction`).then(response => response.data),
  setPost: (postId: string, type: ReactionType) => apiClient.put<PostReactionSummary>(`/api/posts/${postId}/reaction`, { type }).then(response => response.data),
  removePost: (postId: string) => apiClient.delete<PostReactionSummary>(`/api/posts/${postId}/reaction`).then(response => response.data),
}
