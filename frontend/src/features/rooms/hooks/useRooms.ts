import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { RoomMessage } from '../types'
import type { RoomMessagePages } from '../utils/messageReactions'
import { removeMessageFromPages, replaceMessageInPages, updateMessageReactionInPages, upsertMessageInPages } from '../utils/messageReactions'
import { roomService } from '../services/roomService'
import { communityService } from '@/features/communities/services/communityService'
export const roomKeys = {
  all: ['rooms'] as const,
  list: (communityId: string) => [...roomKeys.all, 'community', communityId] as const,
  detail: (communityId: string, roomId: string) => [...roomKeys.all, 'detail', communityId, roomId] as const,
  messages: (roomId: string) => [...roomKeys.all, 'messages', roomId] as const,
  pins: (roomId: string) => [...roomKeys.all, 'pins', roomId] as const,
  search: (roomId: string, query: string) => [...roomKeys.all, 'search', roomId, query] as const,
  unread: (roomId: string) => [...roomKeys.all, 'unread', roomId] as const,
  reactionMutation: (roomId: string) => [...roomKeys.all, 'reaction-mutation', roomId] as const,
}
export function useRooms(communityId: string) { return useQuery({ queryKey: roomKeys.list(communityId), queryFn: () => roomService.list(communityId), enabled: Boolean(communityId) }) }
export function useRoomAdminData(communityId: string, roomId: string, permissions: string[]) {
  const client = useQueryClient()
  const manage = permissions.includes('ROOM_MANAGE')
  const canViewRoles = permissions.includes('COMMUNITY_ROLE_VIEW')
  const canViewMembers = permissions.includes('ROOM_MEMBER_VIEW')
  const canManageMembers = permissions.includes('ROOM_MEMBER_MANAGE')
  const roles = useQuery({ queryKey: ['communities', 'roles', communityId], queryFn: () => communityService.roles(communityId), enabled: Boolean(communityId && manage && canViewRoles) })
  const overrides = useQuery({ queryKey: [...roomKeys.detail(communityId, roomId), 'overrides'], queryFn: () => roomService.overrides(communityId, roomId), enabled: Boolean(communityId && roomId && manage) })
  const members = useQuery({ queryKey: [...roomKeys.detail(communityId, roomId), 'members'], queryFn: () => roomService.members(communityId, roomId), enabled: Boolean(communityId && roomId && (canViewMembers || canManageMembers)) })
  const refreshRooms = async () => { await Promise.all([client.invalidateQueries({ queryKey: roomKeys.list(communityId) }), client.invalidateQueries({ queryKey: roomKeys.detail(communityId, roomId) })]) }
  const refreshMembers = async () => { await Promise.all([client.invalidateQueries({ queryKey: [...roomKeys.detail(communityId, roomId), 'members'] }), refreshRooms()]) }
  const refreshOverrides = async () => { await Promise.all([client.invalidateQueries({ queryKey: [...roomKeys.detail(communityId, roomId), 'overrides'] }), refreshRooms()]) }
  return { roles, overrides, members,
    create: useMutation({ mutationFn: (body: { name: string; description: string | null; type: string; isPublic: boolean; isAiEnabled: boolean }) => roomService.create(communityId, body), onSuccess: refreshRooms }),
    update: useMutation({ mutationFn: ({ id, body }: { id: string; body: { name: string; description: string | null; type: string; isPublic: boolean; isAiEnabled: boolean; position: number } }) => roomService.update(communityId, id, body), onSuccess: refreshRooms }),
    status: useMutation({ mutationFn: ({ id, status }: { id: string; status: string }) => roomService.updateStatus(communityId, id, status), onSuccess: refreshRooms }),
    remove: useMutation({ mutationFn: (id: string) => roomService.deleteRoom(communityId, id), onSuccess: async (_data, id) => { await refreshRooms(); await client.removeQueries({ queryKey: roomKeys.detail(communityId, id) }); await client.removeQueries({ queryKey: roomKeys.messages(id) }); await client.removeQueries({ queryKey: roomKeys.pins(id) }); await client.removeQueries({ queryKey: roomKeys.unread(id) }) } }),
    reorder: useMutation({ mutationFn: (items: { roomId: string; position: number }[]) => roomService.reorder(communityId, items), onSuccess: refreshRooms }),
    setOverrides: useMutation({ mutationFn: ({ roleId, overrides }: { roleId: string; overrides: { code: string; isAllowed: boolean }[] }) => roomService.setOverrides(communityId, roomId, roleId, overrides), onSuccess: refreshOverrides }),
    addMember: useMutation({ mutationFn: (userId: string) => roomService.addMember(communityId, roomId, userId), onSuccess: refreshMembers }),
    removeMember: useMutation({ mutationFn: (userId: string) => roomService.removeMember(communityId, roomId, userId), onSuccess: refreshMembers }),
  }
}
export function useRoom(communityId: string, roomId: string) { return useQuery({ queryKey: roomKeys.detail(communityId, roomId), queryFn: () => roomService.get(communityId, roomId), enabled: Boolean(communityId && roomId) }) }
export function useRoomMessages(roomId: string) { return useInfiniteQuery({ queryKey: roomKeys.messages(roomId), queryFn: ({ pageParam }) => roomService.history(roomId, pageParam ?? undefined), initialPageParam: null as string | null, getNextPageParam: page => page.nextCursor ?? undefined, enabled: Boolean(roomId) }) }
export function useRoomPins(roomId: string, enabled: boolean) { return useQuery({ queryKey: roomKeys.pins(roomId), queryFn: () => roomService.pins(roomId), enabled: Boolean(roomId) && enabled }) }
export function useRoomSearch(roomId: string, query: string, enabled: boolean) { return useQuery({ queryKey: roomKeys.search(roomId, query), queryFn: () => roomService.search(roomId, query), enabled: Boolean(roomId && enabled && query.trim().length >= 2) }) }
export function useUnreadCount(roomId: string) { return useQuery({ queryKey: roomKeys.unread(roomId), queryFn: ({ signal }) => roomService.unreadCount(roomId, signal), enabled: Boolean(roomId) }) }
export function useRoomMessageActions(roomId: string) {
  const client = useQueryClient()
  const cacheNewMessage = (message: RoomMessage) => {
    const key = roomKeys.messages(roomId)
    if (!client.getQueryData<RoomMessagePages>(key)) {
      void client.invalidateQueries({ queryKey: key })
      return
    }
    client.setQueryData<RoomMessagePages>(key, old => upsertMessageInPages(old, message))
  }
  const cacheUpdatedMessage = (message: RoomMessage) => {
    const key = roomKeys.messages(roomId)
    if (!client.getQueryData<RoomMessagePages>(key)) {
      void client.invalidateQueries({ queryKey: key })
      return
    }
    client.setQueryData<RoomMessagePages>(key, old => replaceMessageInPages(old, message))
  }
  const refreshPins = () => client.invalidateQueries({ queryKey: roomKeys.pins(roomId) })
  const refreshMessages = () => client.invalidateQueries({ queryKey: roomKeys.messages(roomId) })
  const reactionCacheKey = roomKeys.messages(roomId)
  const optimisticReaction = {
    onMutate: async ({ messageId, nextType }: { messageId: string; nextType: string | null }) => {
      await client.cancelQueries({ queryKey: reactionCacheKey })
      const current = client.getQueryData<RoomMessagePages>(reactionCacheKey)?.pages
        .flatMap(page => page.items)
        .find(message => message.id === messageId)
      if (!current) return { messageId, previousMyReaction: null, hadCachedMessage: false }
      client.setQueryData<RoomMessagePages>(reactionCacheKey, old =>
        updateMessageReactionInPages(old, messageId, nextType))
      return { messageId, previousMyReaction: current.myReaction, hadCachedMessage: true }
    },
    onError: (_error: unknown, _variables: { messageId: string; nextType: string | null }, context?: { messageId: string; previousMyReaction: string | null; hadCachedMessage: boolean }) => {
      if (!context?.hadCachedMessage) return
      client.setQueryData<RoomMessagePages>(reactionCacheKey, old =>
        updateMessageReactionInPages(old, context.messageId, context.previousMyReaction))
    },
  }
  return {
    send: useMutation({ mutationFn: ({ content, replyToMessageId }: { content: string; replyToMessageId?: string }) => roomService.send(roomId, content, replyToMessageId), onSuccess: cacheNewMessage }),
    edit: useMutation({ mutationFn: ({ messageId, content }: { messageId: string; content: string }) => roomService.edit(roomId, messageId, content), onSuccess: cacheUpdatedMessage }),
    delete: useMutation({
      mutationFn: (messageId: string) => roomService.delete(roomId, messageId),
      onSuccess: (_data, messageId) => {
        client.setQueryData<RoomMessagePages>(roomKeys.messages(roomId), old => removeMessageFromPages(old, messageId))
        void refreshPins()
      },
    }),
    react: useMutation({
      mutationKey: roomKeys.reactionMutation(roomId),
      mutationFn: ({ messageId, nextType }: { messageId: string; nextType: string | null }) =>
        nextType ? roomService.react(roomId, messageId, nextType) : roomService.removeReaction(roomId, messageId),
      ...optimisticReaction,
    }),
    removeReaction: useMutation({ mutationFn: (messageId: string) => roomService.removeReaction(roomId, messageId), onSuccess: refreshMessages }),
    pin: useMutation({ mutationFn: (messageId: string) => roomService.pin(roomId, messageId), onSuccess: refreshPins }),
    unpin: useMutation({ mutationFn: (messageId: string) => roomService.unpin(roomId, messageId), onSuccess: refreshPins }),
    markRead: useMutation({
      mutationFn: (messageId: string) => roomService.markRead(roomId, messageId),
      onSuccess: async (_data, messageId) => {
        const unreadKey = roomKeys.unread(roomId)
        await client.cancelQueries({ queryKey: unreadKey, exact: true })
        const latestId = client.getQueryData<RoomMessagePages>(roomKeys.messages(roomId))?.pages[0]?.items[0]?.id
        if (!latestId || latestId === messageId) client.setQueryData(unreadKey, 0)
      },
    }),
  }
}
