import { apiClient } from '@/services/api/client'
import type { FriendPage, FriendRequest, FriendRequestPage, FriendshipStatusResponse } from '../types'

export const FRIEND_PAGE_SIZE = 20
export const friendshipService = {
  status: (userId: string) => apiClient.get<FriendshipStatusResponse>(`/api/users/${encodeURIComponent(userId)}/friendship-status`).then(r => r.data),
  send: (userId: string) => apiClient.post<FriendRequest>(`/api/users/${encodeURIComponent(userId)}/friend-requests`).then(r => r.data),
  accept: (id: string) => apiClient.post<FriendRequest>(`/api/users/friend-requests/${encodeURIComponent(id)}/accept`).then(r => r.data),
  reject: (id: string) => apiClient.post<FriendRequest>(`/api/users/friend-requests/${encodeURIComponent(id)}/reject`).then(r => r.data),
  cancel: (id: string) => apiClient.delete(`/api/users/friend-requests/${encodeURIComponent(id)}`),
  unfriend: (userId: string) => apiClient.delete(`/api/users/${encodeURIComponent(userId)}/friendship`),
  friends: (userId: string, page: number) => apiClient.get<FriendPage>(`/api/users/${encodeURIComponent(userId)}/friends`, { params: { page, pageSize: FRIEND_PAGE_SIZE } }).then(r => r.data),
  incoming: (page: number) => apiClient.get<FriendRequestPage>('/api/users/me/friend-requests/incoming', { params: { page, pageSize: FRIEND_PAGE_SIZE } }).then(r => r.data),
  outgoing: (page: number) => apiClient.get<FriendRequestPage>('/api/users/me/friend-requests/outgoing', { params: { page, pageSize: FRIEND_PAGE_SIZE } }).then(r => r.data),
}
