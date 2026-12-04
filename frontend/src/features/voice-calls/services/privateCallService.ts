import { apiClient } from '@/services/api/client'
import type { PrivateCall, PrivateCallAccess } from '../types/privateCalls'
import { voiceDeviceConfig } from './voiceSessionCoordinator'

const path = (id: string) => `/api/private-calls/${encodeURIComponent(id)}`
export const privateCallService = {
  start: (conversationId: string) => apiClient.post<PrivateCall>(`/api/private-calls/conversations/${encodeURIComponent(conversationId)}`).then(x => x.data),
  active: () => apiClient.get<PrivateCall | null>('/api/private-calls/active', { validateStatus: s => s === 200 || s === 204 }).then(x => x.status === 204 ? null : x.data),
  get: (id: string) => apiClient.get<PrivateCall>(path(id)).then(x => x.data),
  accept: (id: string) => apiClient.post<PrivateCallAccess>(`${path(id)}/accept`, undefined, voiceDeviceConfig()).then(x => x.data),
  reject: (id: string) => apiClient.post<void>(`${path(id)}/reject`).then(x => x.data),
  cancel: (id: string) => apiClient.post<void>(`${path(id)}/cancel`).then(x => x.data),
  end: (id: string) => apiClient.post<void>(`${path(id)}/end`).then(x => x.data),
  token: (id: string) => apiClient.post<PrivateCallAccess>(`${path(id)}/token`, undefined, voiceDeviceConfig()).then(x => x.data),
  connected: (id: string) => apiClient.post<PrivateCall>(`${path(id)}/connected`).then(x => x.data),
}
