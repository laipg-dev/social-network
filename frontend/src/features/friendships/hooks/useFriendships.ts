import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { userKeys } from '@/features/users/hooks/useUsers'
import { friendshipService } from '../services/friendshipService'

export const friendshipKeys = {
  all: ['friendships'] as const,
  status: (id: string) => [...friendshipKeys.all, 'status', id] as const,
  friends: (id: string, page: number) => [...friendshipKeys.all, 'friends', id, page] as const,
  incoming: (page: number) => [...friendshipKeys.all, 'incoming', page] as const,
  outgoing: (page: number) => [...friendshipKeys.all, 'outgoing', page] as const,
}

export function useFriendshipStatus(id: string) { return useQuery({ queryKey: friendshipKeys.status(id), queryFn: () => friendshipService.status(id), enabled: Boolean(id) }) }
export function useFriendRequests(kind: 'incoming' | 'outgoing', page: number) {
  return useQuery({ queryKey: kind === 'incoming' ? friendshipKeys.incoming(page) : friendshipKeys.outgoing(page), queryFn: () => kind === 'incoming' ? friendshipService.incoming(page) : friendshipService.outgoing(page) })
}
export function useFriends(id: string, page: number) { return useQuery({ queryKey: friendshipKeys.friends(id, page), queryFn: () => friendshipService.friends(id, page), enabled: Boolean(id) }) }
export function useRequestForUser(direction: 'incoming' | 'outgoing', id: string, enabled: boolean) {
  return useQuery({
    queryKey: [...friendshipKeys.all, 'request-for-user', direction, id],
    enabled: Boolean(id) && enabled,
    queryFn: async () => {
      let page = 1
      let totalPages = 1
      do {
        const result = direction === 'incoming' ? await friendshipService.incoming(page) : await friendshipService.outgoing(page)
        totalPages = result.totalPages
        const request = result.items.find(item => direction === 'incoming' ? item.senderId === id : item.receiverId === id)
        if (request) return request
        page += 1
      } while (page <= totalPages)
      return undefined
    },
  })
}

export function useFriendshipMutation() {
  const client = useQueryClient()
  const refresh = async (otherId?: string) => {
    await Promise.all([
      client.invalidateQueries({ queryKey: friendshipKeys.all }),
      client.invalidateQueries({ queryKey: userKeys.all }),
      ...(otherId ? [client.invalidateQueries({ queryKey: friendshipKeys.status(otherId) })] : []),
    ])
  }
  return {
    send: useMutation({ mutationFn: friendshipService.send, onSuccess: (_, id) => refresh(id) }),
    accept: useMutation({ mutationFn: friendshipService.accept, onSuccess: () => refresh() }),
    reject: useMutation({ mutationFn: friendshipService.reject, onSuccess: () => refresh() }),
    cancel: useMutation({ mutationFn: friendshipService.cancel, onSuccess: () => refresh() }),
    unfriend: useMutation({ mutationFn: friendshipService.unfriend, onSuccess: (_, id) => refresh(id) }),
  }
}
