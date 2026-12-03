import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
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
    create: useMutation({ mutationFn: (body: { name: string; description: string | null; type: string; isPublic: boolean }) => roomService.create(communityId, body), onSuccess: refreshRooms }),
    update: useMutation({ mutationFn: ({ id, body }: { id: string; body: { name: string; description: string | null; type: string; isPublic: boolean; position: number } }) => roomService.update(communityId, id, body), onSuccess: refreshRooms }),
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
export function useUnreadCount(roomId: string) { return useQuery({ queryKey: roomKeys.unread(roomId), queryFn: () => roomService.unreadCount(roomId), enabled: Boolean(roomId) }) }
export function useRoomMessageActions(roomId: string) {
  const client = useQueryClient()
  const refresh = async () => { await Promise.all([client.invalidateQueries({ queryKey: roomKeys.messages(roomId) }), client.invalidateQueries({ queryKey: roomKeys.pins(roomId) }), client.invalidateQueries({ queryKey: roomKeys.unread(roomId) })]) }
  return {
    send: useMutation({ mutationFn: ({ content, replyToMessageId }: { content: string; replyToMessageId?: string }) => roomService.send(roomId, content, replyToMessageId), onSuccess: refresh }),
    edit: useMutation({ mutationFn: ({ messageId, content }: { messageId: string; content: string }) => roomService.edit(roomId, messageId, content), onSuccess: refresh }),
    delete: useMutation({ mutationFn: (messageId: string) => roomService.delete(roomId, messageId), onSuccess: refresh }),
    react: useMutation({ mutationFn: ({ messageId, type }: { messageId: string; type: string }) => roomService.react(roomId, messageId, type), onSuccess: refresh }),
    removeReaction: useMutation({ mutationFn: (messageId: string) => roomService.removeReaction(roomId, messageId), onSuccess: refresh }),
    pin: useMutation({ mutationFn: (messageId: string) => roomService.pin(roomId, messageId), onSuccess: refresh }),
    unpin: useMutation({ mutationFn: (messageId: string) => roomService.unpin(roomId, messageId), onSuccess: refresh }),
    markRead: useMutation({ mutationFn: (messageId: string) => roomService.markRead(roomId, messageId), onSuccess: () => client.invalidateQueries({ queryKey: roomKeys.unread(roomId) }) }),
  }
}
