import { useInfiniteQuery } from '@tanstack/react-query'
import { feedService } from '../services/feedService'

export const feedQueryKey = ['feed'] as const
export const communityFeedQueryKey = (communityId: string) => [...feedQueryKey, 'community', communityId] as const

export function useFeed() {
  return useInfiniteQuery({
    queryKey: feedQueryKey,
    queryFn: ({ pageParam }) => feedService.getPage(pageParam),
    initialPageParam: 1,
    getNextPageParam: lastPage => lastPage.page < lastPage.totalPages ? lastPage.page + 1 : undefined,
  })
}

export function useCommunityFeed(communityId: string) {
  return useInfiniteQuery({
    queryKey: communityFeedQueryKey(communityId),
    queryFn: ({ pageParam }) => feedService.getCommunityPage(communityId, pageParam),
    initialPageParam: 1,
    getNextPageParam: lastPage => lastPage.page < lastPage.totalPages ? lastPage.page + 1 : undefined,
    enabled: Boolean(communityId),
  })
}
