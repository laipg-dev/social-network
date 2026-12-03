type RoomMicrophone = { muteForPrivateCall: () => Promise<void>; restoreAfterPrivateCall: () => Promise<void> }

const rooms = new Set<RoomMicrophone>()
const channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('social-network-private-call-mic')
let privateCallActive = false
const tabId = typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`
let lockOwner: string | null = null
let lockExpiresAt = 0

function setLock(active: boolean, owner: string | null, expiresAt: number) {
  privateCallActive = active && expiresAt > Date.now()
  lockOwner = privateCallActive ? owner : null
  lockExpiresAt = privateCallActive ? expiresAt : 0
  if (privateCallActive) void Promise.all([...rooms].map(room => room.muteForPrivateCall()))
  else void Promise.all([...rooms].map(room => room.restoreAfterPrivateCall()))
}

channel?.addEventListener('message', (event: MessageEvent<{ active?: boolean; owner?: string; expiresAt?: number }>) => {
  const message = event.data
  if (message?.active && typeof message.owner === 'string' && typeof message.expiresAt === 'number')
    setLock(true, message.owner, message.expiresAt)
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
  // Mute every locally published room track before the private call creates its track.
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
