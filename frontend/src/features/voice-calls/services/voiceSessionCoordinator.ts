import { apiClient } from '@/services/api/client'

type SessionState = { sessionId: string; version: number; microphoneEffective: boolean; microphoneDesired: boolean; leaseExpiresAt: string; restoreAllowed?: boolean }
type RoomMicrophone = { muteForPrivateCall: () => Promise<void>; restoreAfterPrivateCall: () => Promise<void> }

const rooms = new Set<RoomMicrophone>()
const channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('social-network-private-call-mic')
let privateCallActive = false
const tabId = typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`
let lockOwner: string | null = null
let lockExpiresAt = 0

export function getVoiceDeviceId() {
  const key = 'social-network.voice-device-id'
  let id = sessionStorage.getItem(key)
  if (!id) { id = crypto.randomUUID(); sessionStorage.setItem(key, id) }
  return id
}

export const voiceDeviceConfig = () => ({ headers: { 'X-Voice-Device-Id': getVoiceDeviceId() } })
const sessionPath = (id: string) => `/api/voice-sessions/${encodeURIComponent(id)}`

export const voiceSessionApi = {
  heartbeat: (id: string) => apiClient.post<SessionState>(`${sessionPath(id)}/heartbeat`, undefined, voiceDeviceConfig()).then(r => r.data),
  reconcile: (id: string) => apiClient.post<SessionState>(`${sessionPath(id)}/reconcile`, undefined, voiceDeviceConfig()).then(r => r.data),
  microphone: (id: string, version: number, enabled: boolean, preserveDesired = false, reserveOnly = false) => apiClient.post<SessionState>(`${sessionPath(id)}/microphone`, { version, enabled, preserveDesired, reserveOnly }, voiceDeviceConfig()).then(r => r.data),
  release: (id: string, version: number) => apiClient.post<void>(`${sessionPath(id)}/release`, { version }, voiceDeviceConfig()).then(r => r.data),
}

/** Retry only transient transport/server failures; conflicts and authorization errors need reconciliation. */
export async function releaseVoiceSession(id: string, version: number) {
  let lastError: unknown
  for (let attempt = 0; attempt < 3; attempt++) {
    try { return await voiceSessionApi.release(id, version) }
    catch (error) {
      lastError = error
      const status = error && typeof error === 'object' ? (error as { status?: unknown }).status : undefined
      if (typeof status === 'number' && status >= 400 && status < 500) throw error
      if (attempt < 2) await new Promise(resolve => window.setTimeout(resolve, 250 * (2 ** attempt)))
    }
  }
  throw lastError
}

/** Return a user-facing explanation for coordinator conflicts without retrying the request. */
export function voiceConflictMessage(error: unknown) {
  if (!error || typeof error !== 'object') return null
  const failure = error as { status?: unknown; code?: unknown }
  if (failure.status !== 409) return null
  switch (failure.code) {
    case 'VOICE_MICROPHONE_MUTE_UNVERIFIED':
    case 'VOICE_MICROPHONE_STATE_UNVERIFIED':
      return 'The server could not verify that voice audio is muted. Your microphone is kept off; try rejoining when the connection is stable.'
    case 'VOICE_MICROPHONE_CONFLICT':
      return 'Another active voice session owns your microphone. Leave that session before enabling audio here.'
    case 'VOICE_SESSION_VERSION_CONFLICT':
      return 'Voice session state changed in another tab or device. The session was refreshed; try your action again.'
    case 'VOICE_SESSION_EXPIRED':
      return 'This voice session has expired. Leave and rejoin to continue.'
    default:
      return 'The voice session is in conflict with its current server state. Refresh the session before continuing.'
  }
}

function setLock(active: boolean, owner: string | null, expiresAt: number) {
  privateCallActive = active && expiresAt > Date.now()
  lockOwner = privateCallActive ? owner : null
  lockExpiresAt = privateCallActive ? expiresAt : 0
  if (privateCallActive) void Promise.all([...rooms].map(room => room.muteForPrivateCall()))
  else void Promise.all([...rooms].map(room => room.restoreAfterPrivateCall()))
}

channel?.addEventListener('message', (event: MessageEvent<{ active?: boolean; owner?: string; expiresAt?: number }>) => {
  const message = event.data
  if (message?.active && typeof message.owner === 'string' && typeof message.expiresAt === 'number') setLock(true, message.owner, message.expiresAt)
  else setLock(false, null, 0)
})

window.setInterval(() => {
  if (privateCallActive && lockOwner === tabId) {
    lockExpiresAt = Date.now() + 15_000
    channel?.postMessage({ active: true, owner: tabId, expiresAt: lockExpiresAt })
  } else if (privateCallActive && lockExpiresAt <= Date.now()) setLock(false, null, 0)
}, 5_000)

export function registerVoiceRoomMicrophone(room: RoomMicrophone) {
  rooms.add(room)
  if (privateCallActive) void room.muteForPrivateCall()
  return () => rooms.delete(room)
}

export async function activatePrivateCallMicrophoneLock() {
  await Promise.all([...rooms].map(room => room.muteForPrivateCall()))
  setLock(true, tabId, Date.now() + 15_000)
  channel?.postMessage({ active: true, owner: tabId, expiresAt: lockExpiresAt })
}

export function releasePrivateCallMicrophoneLock() {
  setLock(false, null, 0)
  channel?.postMessage({ active: false })
}

export function isPrivateCallMicrophoneLocked() {
  if (privateCallActive && lockExpiresAt <= Date.now()) setLock(false, null, 0)
  return privateCallActive
}
