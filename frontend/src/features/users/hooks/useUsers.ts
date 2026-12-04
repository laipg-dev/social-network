import { useQuery } from '@tanstack/react-query'
import { userService, USER_PAGE_SIZE } from '../services/userService'
import { profilePostsQueryKey } from './profilePostsQuery'
import { postService } from '@/features/posts/services/postService'

export const userKeys = {
  all: ['users'] as const,
  search: (query: string, page: number) => [...userKeys.all, 'search', query, page] as const,
  profile: (userId: string) => [...userKeys.all, 'profile', userId] as const,
}

export function useUserSearch(query: string, page: number) {
  return useQuery({ queryKey: userKeys.search(query, page), queryFn: () => userService.search(query, page, USER_PAGE_SIZE), enabled: query.length > 0 })
}

export function usePublicProfile(userId: string) {
  return useQuery({ queryKey: userKeys.profile(userId), queryFn: () => userService.getPublicProfile(userId), enabled: Boolean(userId) })
}

export function useProfilePosts(userId: string, page: number) {
  return useQuery({
    queryKey: profilePostsQueryKey(userId, page),
    queryFn: () => postService.getByUser(userId, page, USER_PAGE_SIZE),
    enabled: Boolean(userId),
  })
}
