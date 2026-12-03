import { useInfiniteQuery } from '@tanstack/react-query'
import { feedService } from '../services/feedService'

export const feedQueryKey = ['feed'] as const

export function useFeed() {
  return useInfiniteQuery({
    queryKey: feedQueryKey,
    queryFn: ({ pageParam }) => feedService.getPage(pageParam),
    initialPageParam: 1,
    getNextPageParam: lastPage => lastPage.page < lastPage.totalPages ? lastPage.page + 1 : undefined,
  })
}
