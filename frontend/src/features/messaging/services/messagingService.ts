import { apiClient } from '@/services/api/client'
import type { ConversationSummary, DirectMessage, DirectMessagePage, GroupConversation } from '../types'
const base = '/api/direct-messages'
export const messagingService = {
  list: () => apiClient.get<ConversationSummary[]>(`${base}/conversations`).then(r => r.data),
  get: (id: string) => apiClient.get<ConversationSummary>(`${base}/conversations/${encodeURIComponent(id)}`).then(r => r.data),
  getOrCreate: (otherUserId: string) => apiClient.post<{ conversationId: string }>(`${base}/conversations/${encodeURIComponent(otherUserId)}`).then(r => r.data),
  history: (id: string, before?: string) => apiClient.get<DirectMessagePage>(`${base}/conversations/${encodeURIComponent(id)}/messages`, { params: { before, limit: 50 } }).then(r => r.data),
  send: (id: string, content: string) => apiClient.post<DirectMessage>(`${base}/conversations/${encodeURIComponent(id)}/messages`, { content }).then(r => r.data),
  edit: (id: string, content: string) => apiClient.put<DirectMessage>(`${base}/messages/${encodeURIComponent(id)}`, { content }).then(r => r.data),
  delete: (id: string) => apiClient.delete<void>(`${base}/messages/${encodeURIComponent(id)}`),
  markRead: (id: string) => apiClient.put<{ previousUnreadCount: number }>(`${base}/conversations/${encodeURIComponent(id)}/read`).then(r => r.data),
  createGroup: (name: string, memberIds: string[]) => apiClient.post<GroupConversation>(`${base}/groups`, { name, memberIds }).then(r => r.data),
  getGroup: (id: string) => apiClient.get<GroupConversation>(`${base}/groups/${encodeURIComponent(id)}`).then(r => r.data),
  renameGroup: (id: string, name: string) => apiClient.put<GroupConversation>(`${base}/groups/${encodeURIComponent(id)}`, { name }).then(r => r.data),
  addGroupMembers: (id: string, memberIds: string[]) => apiClient.post<GroupConversation>(`${base}/groups/${encodeURIComponent(id)}/members`, { memberIds }).then(r => r.data),
  removeGroupMember: (id: string, memberId: string) => apiClient.delete<void>(`${base}/groups/${encodeURIComponent(id)}/members/${encodeURIComponent(memberId)}`),
  leaveGroup: (id: string) => apiClient.post<void>(`${base}/groups/${encodeURIComponent(id)}/leave`),
  setGroupRole: (id: string, memberId: string, role: string) => apiClient.put<void>(`${base}/groups/${encodeURIComponent(id)}/members/${encodeURIComponent(memberId)}/role`, { role }),
}
