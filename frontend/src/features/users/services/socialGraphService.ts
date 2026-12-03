import { apiClient } from '@/services/api/client'
import type { PublicUserPage } from '../types'

const base = '/api/users'
export const SOCIAL_GRAPH_PAGE_SIZE = 20
export const socialGraphService = {
  followStatus: (id: string) => apiClient.get<{ isFollowing: boolean }>(`${base}/${encodeURIComponent(id)}/follow-status`).then(r => r.data),
  follow: (id: string) => apiClient.put<void>(`${base}/${encodeURIComponent(id)}/follow`),
  unfollow: (id: string) => apiClient.delete<void>(`${base}/${encodeURIComponent(id)}/follow`),
  followers: (id: string, page: number) => apiClient.get<PublicUserPage>(`${base}/${encodeURIComponent(id)}/followers`, { params: { page, pageSize: SOCIAL_GRAPH_PAGE_SIZE } }).then(r => r.data),
  following: (id: string, page: number) => apiClient.get<PublicUserPage>(`${base}/${encodeURIComponent(id)}/following`, { params: { page, pageSize: SOCIAL_GRAPH_PAGE_SIZE } }).then(r => r.data),
  blocked: (page: number) => apiClient.get<PublicUserPage>(`${base}/me/blocked`, { params: { page, pageSize: SOCIAL_GRAPH_PAGE_SIZE } }).then(r => r.data),
  block: (id: string) => apiClient.put<void>(`${base}/${encodeURIComponent(id)}/block`),
  unblock: (id: string) => apiClient.delete<void>(`${base}/${encodeURIComponent(id)}/block`),
}
