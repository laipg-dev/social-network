import { apiClient } from '@/services/api/client'
import type { Room, RoomMessage, RoomMessagePage, RoomMember, RoomPermissionOverride } from '../types'
import type { VoiceCallAccess } from '@/features/voice-calls/types'
import { voiceDeviceConfig } from '@/features/voice-calls/services/voiceSessionCoordinator'
const base = (roomId: string) => `/api/rooms/${encodeURIComponent(roomId)}/messages`
export const roomService = {
  list: (communityId: string) => apiClient.get<Room[]>(`/api/communities/${encodeURIComponent(communityId)}/rooms`).then(r => r.data),
  get: (communityId: string, roomId: string) => apiClient.get<Room>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}`).then(r => r.data),
  voiceToken: (communityId: string, roomId: string) => apiClient.post<VoiceCallAccess>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/voice/token`, undefined, voiceDeviceConfig()).then(r => r.data),
  voiceMuteMember: (communityId: string, roomId: string, userId: string) => apiClient.post<void>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/voice/members/${encodeURIComponent(userId)}/mute`),
  voiceKickMember: (communityId: string, roomId: string, userId: string) => apiClient.post<void>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/voice/members/${encodeURIComponent(userId)}/kick`),
  create: (communityId: string, body: { name: string; description: string | null; type: string; isPublic: boolean; isAiEnabled: boolean }) => apiClient.post<Room>(`/api/communities/${encodeURIComponent(communityId)}/rooms`, body).then(r => r.data),
  update: (communityId: string, roomId: string, body: { name: string; description: string | null; type: string; isPublic: boolean; isAiEnabled: boolean; position: number }) => apiClient.put<Room>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}`, body).then(r => r.data),
  updateStatus: (communityId: string, roomId: string, status: string) => apiClient.patch<Room>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/status`, { status }).then(r => r.data),
  deleteRoom: (communityId: string, roomId: string) => apiClient.delete<void>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}`),
  reorder: (communityId: string, items: { roomId: string; position: number }[]) => apiClient.put<Room[]>(`/api/communities/${encodeURIComponent(communityId)}/rooms/order`, { items }).then(r => r.data),
  overrides: (communityId: string, roomId: string) => apiClient.get<RoomPermissionOverride[]>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/permissions`).then(r => r.data),
  setOverrides: (communityId: string, roomId: string, roleId: string, overrides: { code: string; isAllowed: boolean }[]) => apiClient.put<RoomPermissionOverride[]>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/roles/${encodeURIComponent(roleId)}/permissions`, { overrides }).then(r => r.data),
  members: (communityId: string, roomId: string) => apiClient.get<RoomMember[]>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/members`).then(r => r.data),
  addMember: (communityId: string, roomId: string, userId: string) => apiClient.post<RoomMember>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/members`, { userId }).then(r => r.data),
  removeMember: (communityId: string, roomId: string, userId: string) => apiClient.delete<void>(`/api/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(roomId)}/members/${encodeURIComponent(userId)}`),
  history: (roomId: string, before?: string) => apiClient.get<RoomMessagePage>(base(roomId), { params: { before, limit: 50 } }).then(r => r.data),
  getMessage: (roomId: string, messageId: string) => apiClient.get<RoomMessage>(`${base(roomId)}/${encodeURIComponent(messageId)}`).then(r => r.data),
  send: (roomId: string, content: string, replyToMessageId?: string) => apiClient.post<RoomMessage>(base(roomId), { content, replyToMessageId }).then(r => r.data),
  edit: (roomId: string, messageId: string, content: string) => apiClient.put<RoomMessage>(`${base(roomId)}/${encodeURIComponent(messageId)}`, { content }).then(r => r.data),
  delete: (roomId: string, messageId: string) => apiClient.delete<void>(`${base(roomId)}/${encodeURIComponent(messageId)}`),
  react: (roomId: string, messageId: string, type: string) => apiClient.put<void>(`${base(roomId)}/${encodeURIComponent(messageId)}/reaction`, { type }),
  removeReaction: (roomId: string, messageId: string) => apiClient.delete<void>(`${base(roomId)}/${encodeURIComponent(messageId)}/reaction`),
  pin: (roomId: string, messageId: string) => apiClient.put<void>(`${base(roomId)}/${encodeURIComponent(messageId)}/pin`),
  unpin: (roomId: string, messageId: string) => apiClient.delete<void>(`${base(roomId)}/${encodeURIComponent(messageId)}/pin`),
  pins: (roomId: string) => apiClient.get<RoomMessage[]>(`${base(roomId)}/pins`).then(r => r.data),
  search: (roomId: string, query: string) => apiClient.get<RoomMessagePage>(`${base(roomId)}/search`, { params: { q: query, limit: 50 } }).then(r => r.data),
  markRead: (roomId: string, messageId: string) => apiClient.put<void>(`${base(roomId)}/read-state/${encodeURIComponent(messageId)}`),
  unreadCount: (roomId: string, signal?: AbortSignal) => apiClient.get<{ count: number }>(`${base(roomId)}/unread-count`, { signal }).then(r => r.data.count),
}
