import { apiClient } from '@/services/api/client'
import type { PublicUser, PublicUserPage } from '../types'

export const USER_PAGE_SIZE = 20

export const userService = {
  search: (query: string, page: number, pageSize = USER_PAGE_SIZE) =>
    apiClient.get<PublicUserPage>('/api/users/search', { params: { q: query, page, pageSize } }).then(response => response.data),
  getPublicProfile: (userId: string) =>
    apiClient.get<PublicUser>(`/api/users/${encodeURIComponent(userId)}/profile`).then(response => response.data),
}
