import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messagingService } from '../services/messagingService'
import type { ConversationSummary, DirectMessagePage } from '../types'
export const messageKeys = { all: ['messaging'] as const, conversations: () => [...messageKeys.all, 'conversations'] as const, conversation: (id: string) => [...messageKeys.all, 'conversation', id] as const, history: (id: string) => [...messageKeys.all, 'history', id] as const }
export function useConversations() { return useQuery({ queryKey: messageKeys.conversations(), queryFn: messagingService.list }) }
export function useConversation(id: string) { return useQuery({ queryKey: messageKeys.conversation(id), queryFn: () => messagingService.get(id), enabled: Boolean(id) }) }
export function useGroupConversation(id: string) { return useQuery({ queryKey: [...messageKeys.conversation(id), 'group-details'], queryFn: () => messagingService.getGroup(id), enabled: Boolean(id) }) }
export function useMessageHistory(id: string) { return useInfiniteQuery({ queryKey: messageKeys.history(id), queryFn: ({ pageParam }) => messagingService.history(id, pageParam ?? undefined), initialPageParam: null as string | null, getNextPageParam: page => page.nextCursor ?? undefined, enabled: Boolean(id) }) }
export function useMessagingActions() {
  const client = useQueryClient()
  const refresh = async (id?: string) => { await Promise.all([client.invalidateQueries({ queryKey: messageKeys.conversations() }), ...(id ? [client.invalidateQueries({ queryKey: messageKeys.history(id) }), client.invalidateQueries({ queryKey: messageKeys.conversation(id) })] : [])]) }
  return {
    getOrCreate: useMutation({ mutationFn: messagingService.getOrCreate, onSuccess: () => refresh() }),
    createGroup: useMutation({ mutationFn: ({ name, memberIds }: { name: string; memberIds: string[] }) => messagingService.createGroup(name, memberIds), onSuccess: () => refresh() }),
  }
}
export function useGroupManagement(id: string) {
  const client = useQueryClient()
  const key = [...messageKeys.conversation(id), 'group-details'] as const
  const refresh = async (removed = false) => { await Promise.all([client.invalidateQueries({ queryKey: messageKeys.conversations() }), client.invalidateQueries({ queryKey: messageKeys.conversation(id) }), client.invalidateQueries({ queryKey: key }), ...(removed ? [client.removeQueries({ queryKey: messageKeys.history(id) })] : [])]) }
  return {
    rename: useMutation({ mutationFn: (name: string) => messagingService.renameGroup(id, name), onSuccess: async data => { client.setQueryData(key, data); await refresh() } }),
    addMembers: useMutation({ mutationFn: (memberIds: string[]) => messagingService.addGroupMembers(id, memberIds), onSuccess: async data => { client.setQueryData(key, data); await refresh() } }),
    removeMember: useMutation({ mutationFn: (memberId: string) => messagingService.removeGroupMember(id, memberId), onSuccess: () => refresh() }),
    leave: useMutation({ mutationFn: () => messagingService.leaveGroup(id), onSuccess: () => refresh(true) }),
    setRole: useMutation({ mutationFn: ({ memberId, role }: { memberId: string; role: string }) => messagingService.setGroupRole(id, memberId, role), onSuccess: () => refresh() }),
  }
}
export function useSendMessage(id: string) {
  const client = useQueryClient()
  return useMutation({ mutationFn: (content: string) => messagingService.send(id, content), onSuccess: async message => {
      const key = messageKeys.history(id)
      client.setQueryData(key, (old: { pages: DirectMessagePage[]; pageParams: (string | null)[] } | undefined) => old ? { ...old, pages: old.pages.map((page, index) => index === 0 && !page.items.some(item => item.id === message.id) ? { ...page, items: [message, ...page.items] } : page) } : old)
      const update = (item: ConversationSummary) => item.id === id
        ? { ...item, lastMessage: message.content, lastMessageAt: message.createdAt }
        : item
      client.setQueryData<ConversationSummary[]>(messageKeys.conversations(), old =>
        old?.map(update).sort((a, b) => Date.parse(b.lastMessageAt ?? '') - Date.parse(a.lastMessageAt ?? '')))
      client.setQueryData<ConversationSummary>(messageKeys.conversation(id), old => old ? update(old) : old)
  } })
}

function updateCachedMessage(client: ReturnType<typeof useQueryClient>, id: string, change: (message: DirectMessagePage['items'][number]) => DirectMessagePage['items'][number]) {
  client.setQueryData(messageKeys.history(id), (old: { pages: DirectMessagePage[]; pageParams: (string | null)[] } | undefined) => old ? { ...old, pages: old.pages.map(page => ({ ...page, items: page.items.map(message => change(message)) })) } : old)
}
export function useEditMessage(conversationId: string) {
  const client = useQueryClient()
  return useMutation({ mutationFn: ({ messageId, content }: { messageId: string; content: string }) => messagingService.edit(messageId, content), onSuccess: async message => {
    updateCachedMessage(client, conversationId, current => current.id === message.id ? message : current)
    await Promise.all([client.invalidateQueries({ queryKey: messageKeys.conversations() }), client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })])
  } })
}
export function useDeleteMessage(conversationId: string) {
  const client = useQueryClient()
  return useMutation({ mutationFn: (messageId: string) => messagingService.delete(messageId), onSuccess: async () => {
    await Promise.all([client.invalidateQueries({ queryKey: messageKeys.history(conversationId) }), client.invalidateQueries({ queryKey: messageKeys.conversations() }), client.invalidateQueries({ queryKey: messageKeys.conversation(conversationId) })])
  } })
}
export function useMarkConversationRead(conversationId: string) {
  const client = useQueryClient()
  return useMutation({ mutationFn: () => messagingService.markRead(conversationId), onSuccess: async () => {
    client.setQueryData(messageKeys.conversations(), (old: ConversationSummary[] | undefined) => old?.map(item => item.id === conversationId ? { ...item, unreadCount: 0 } : item))
    client.setQueryData(messageKeys.conversation(conversationId), (old: ConversationSummary | undefined) => old ? { ...old, unreadCount: 0 } : old)
  } })
}
