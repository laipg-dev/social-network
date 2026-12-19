import { apiClient } from '@/services/api/client'
import type { FeedPage } from '../types'

export const FEED_PAGE_SIZE = 20

export const feedService = {
  getPage: (page: number, pageSize = FEED_PAGE_SIZE) =>
    apiClient.get<FeedPage>('/api/posts', { params: { page, pageSize } }).then(response => response.data),
  getCommunityPage: (communityId: string, page: number, pageSize = FEED_PAGE_SIZE) =>
    apiClient.get<FeedPage>('/api/posts', { params: { communityId, page, pageSize } }).then(response => response.data),
}
