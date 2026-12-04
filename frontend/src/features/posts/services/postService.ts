import { apiClient } from '@/services/api/client'
import type { FeedPage } from '@/features/feed/types'
import type { CreatePostInput, Post, PostMedia, UpdatePostInput } from '../types'

export const postService = {
  create: (input: CreatePostInput) => {
    const data = new FormData()
    data.append('Content', input.content)
    data.append('Visibility', input.visibility)
    input.images.forEach(image => data.append('Images', image))
    return apiClient.post<Post>('/api/posts', data).then(response => response.data)
  },
  update: (id: string, input: UpdatePostInput) =>
    apiClient.put<Post>(`/api/posts/${id}`, { content: input.content || null, visibility: input.visibility }).then(response => response.data),
  addMedia: (id: string, file: File) => {
    const data = new FormData()
    data.append('file', file)
    return apiClient.post<PostMedia>(`/api/posts/${id}/media`, data).then(response => response.data)
  },
  deleteMedia: (id: string, mediaId: string) => apiClient.delete<void>(`/api/posts/${id}/media/${mediaId}`),
  delete: (id: string) => apiClient.delete(`/api/posts/${id}`),
  getById: (id: string) => apiClient.get<Post>(`/api/posts/${id}`).then(response => response.data),
  getByUser: (userId: string, page: number, pageSize = 20) =>
    apiClient.get<FeedPage>(`/api/posts/users/${encodeURIComponent(userId)}`, { params: { page, pageSize } }).then(response => response.data),
  getMedia: (id: string) => apiClient.get<PostMedia[]>(`/api/posts/${id}/media`).then(response => response.data),
  getDetail: async (id: string) => {
    const [post, media] = await Promise.all([postService.getById(id), postService.getMedia(id)])
    return { ...post, media }
  },
}
