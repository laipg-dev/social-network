import { apiClient } from '@/services/api/client'
import type { ActiveVoiceCall, VoiceCallAccess } from '../types'

const calls = (groupId: string) => `/api/groups/${encodeURIComponent(groupId)}/calls`
export const voiceCallService = {
  start: (groupId: string) => apiClient.post<VoiceCallAccess>(calls(groupId)).then(r => r.data),
  active: (groupId: string) => apiClient.get<ActiveVoiceCall | null>(`${calls(groupId)}/active`, { validateStatus: status => status === 200 || status === 204 }).then(r => r.status === 204 ? null : r.data),
  join: (groupId: string) => apiClient.post<VoiceCallAccess>(`${calls(groupId)}/join`).then(r => r.data),
  leave: (groupId: string) => apiClient.post<void>(`${calls(groupId)}/leave`).then(r => r.data),
  end: (groupId: string) => apiClient.post<void>(`${calls(groupId)}/end`).then(r => r.data),
}
