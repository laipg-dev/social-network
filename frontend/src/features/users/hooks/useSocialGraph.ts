import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { socialGraphService } from '../services/socialGraphService'
import { userKeys } from './useUsers'

export const socialGraphKeys = {
  all: ['social-graph'] as const,
  followStatus: (id: string) => [...socialGraphKeys.all, 'follow-status', id] as const,
  followers: (id: string, page: number) => [...socialGraphKeys.all, 'followers', id, page] as const,
  following: (id: string, page: number) => [...socialGraphKeys.all, 'following', id, page] as const,
  blocked: (page: number) => [...socialGraphKeys.all, 'blocked', page] as const,
  blockedCheck: (id: string) => [...socialGraphKeys.all, 'blocked-check', id] as const,
}
export function useFollowStatus(id: string) { return useQuery({ queryKey: socialGraphKeys.followStatus(id), queryFn: () => socialGraphService.followStatus(id), enabled: Boolean(id) }) }
export function useFollowers(id: string, page: number) { return useQuery({ queryKey: socialGraphKeys.followers(id, page), queryFn: () => socialGraphService.followers(id, page), enabled: Boolean(id) }) }
export function useFollowing(id: string, page: number) { return useQuery({ queryKey: socialGraphKeys.following(id, page), queryFn: () => socialGraphService.following(id, page), enabled: Boolean(id) }) }
export function useBlockedUsers(page: number) { return useQuery({ queryKey: socialGraphKeys.blocked(page), queryFn: () => socialGraphService.blocked(page) }) }
export function useIsBlocked(id: string) {
  const client = useQueryClient()
  return useQuery({ queryKey: socialGraphKeys.blockedCheck(id), enabled: Boolean(id), queryFn: async () => {
    let page = 1
    for (;;) {
      const result = await client.fetchQuery({ queryKey: socialGraphKeys.blocked(page), queryFn: () => socialGraphService.blocked(page), staleTime: 15_000 })
      if (result.items.some(user => user.userId === id)) return true
      if (page >= result.totalPages) return false
      page += 1
    }
  } })
}
export function useSocialGraphActions(id?: string) {
  const client = useQueryClient()
  const refresh = async (target?: string) => {
    await Promise.all([
      client.invalidateQueries({ queryKey: socialGraphKeys.all }),
      client.invalidateQueries({ queryKey: userKeys.all }),
      ...(target ? [client.invalidateQueries({ queryKey: socialGraphKeys.followStatus(target) }), client.invalidateQueries({ queryKey: socialGraphKeys.blockedCheck(target) })] : []),
    ])
  }
  return {
    follow: useMutation({ mutationFn: (target: string) => socialGraphService.follow(target), onSuccess: (_, target) => refresh(target) }),
    unfollow: useMutation({ mutationFn: (target: string) => socialGraphService.unfollow(target), onSuccess: (_, target) => refresh(target) }),
    block: useMutation({ mutationFn: (target: string) => socialGraphService.block(target), onSuccess: (_, target) => refresh(target) }),
    unblock: useMutation({ mutationFn: (target: string) => socialGraphService.unblock(target), onSuccess: (_, target) => refresh(target) }),
    targetId: id,
  }
}
