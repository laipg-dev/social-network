import { useCallback, useEffect, useRef, useState } from 'react'
import { RoomEvent, type Room, type Track } from 'livekit-client'
import { liveKitRoomFactory } from '@/services/livekit'
import type { VoiceCallAccess } from '../types'
import { isPrivateCallMicrophoneLocked, registerVoiceRoomMicrophone, releasePrivateCallMicrophoneLock, releaseVoiceSession, voiceConflictMessage, voiceSessionApi } from '../services/voiceSessionCoordinator'

export type VoiceRoomStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected' | 'error'
export type VoiceRoomParticipant = {
  identity: string
  userId: string | null
  muted: boolean
}
function trackVoiceRequest<T>(pending: Set<Promise<unknown>>, request: Promise<T>) {
  const settled = { callback: () => {} }
  const tracked = request.finally(() => settled.callback())
  settled.callback = () => pending.delete(tracked)
  pending.add(tracked)
  return tracked
}

export function useVoiceRoom(access: VoiceCallAccess | null, privateCall = false) {
  const [status, setStatus] = useState<VoiceRoomStatus>('disconnected')
  const [muted, setMuted] = useState(false)
  const [participants, setParticipants] = useState<VoiceRoomParticipant[]>([])
  const [error, setError] = useState<string | null>(null)
  const roomRef = useRef<Room | null>(null)
  const pendingRequestsRef = useRef(new Map<Room, Set<Promise<unknown>>>())
  const roomMuteBeforeCall = useRef<boolean | null>(null)
  const versionRef = useRef(access?.version ?? 0)
  const reportedMicRef = useRef<boolean | null>(null)
  const syncMicrophoneRef = useRef<((enabled: boolean, preserveDesired: boolean) => Promise<void>) | null>(null)
  const desiredMicrophoneRef = useRef(false)
  const preserveDesiredRef = useRef(true)

  useEffect(() => {
    if (!access) return
    let active = true
    let heartbeatTimer = 0
    const pendingRequestsByRoom = pendingRequestsRef.current
    versionRef.current = access.version
    let unregisterMicrophone: () => void = () => {}
    const room = liveKitRoomFactory.create({ adaptiveStream: true, dynacast: true })
    const pendingRequests = new Set<Promise<unknown>>()
    pendingRequestsByRoom.set(room, pendingRequests)
    const trackRequest = <T,>(request: Promise<T>) => trackVoiceRequest(pendingRequests, request)
    const applyVersion = (version: number) => { versionRef.current = Math.max(versionRef.current, version) }
    roomRef.current = room
    desiredMicrophoneRef.current = false
    setMuted(true)
    let microphoneSync: Promise<void> | null = null
    const updateParticipants = () => {
      if (!active) return
      setParticipants(Array.from(room.remoteParticipants.values(), participant => {
        const identityMatch = participant.identity.match(/([0-9a-f]{32})$/i)
        const userId = identityMatch?.[1]
          ? `${identityMatch[1].slice(0, 8)}-${identityMatch[1].slice(8, 12)}-${identityMatch[1].slice(12, 16)}-${identityMatch[1].slice(16, 20)}-${identityMatch[1].slice(20)}`
          : null
        return {
          identity: participant.identity,
          userId,
          muted: !participant.isMicrophoneEnabled,
        }
      }))
    }
    const syncMute = () => {
      const enabled = room.localParticipant.isMicrophoneEnabled
      if (active && (!microphoneSync || desiredMicrophoneRef.current === enabled)) setMuted(!enabled)
    }
    const syncAfterConflict = async (cause: unknown) => {
      const message = voiceConflictMessage(cause)
      desiredMicrophoneRef.current = false
      preserveDesiredRef.current = true
      await room.localParticipant.setMicrophoneEnabled(false).catch(() => undefined)
      syncMute()
      reportedMicRef.current = null
      if (access.sessionId) {
        try {
          const state = await trackRequest(voiceSessionApi.reconcile(access.sessionId).then(value => { applyVersion(value.version); return value }))
          if (!state.microphoneEffective) reportedMicRef.current = false
        } catch { /* Keep the local microphone off if the server cannot reconcile this conflict. */ }
      }
      return message
    }
    const scheduleMicrophoneSync = (enabled: boolean, preserveDesired: boolean) => {
      desiredMicrophoneRef.current = enabled
      preserveDesiredRef.current = preserveDesired
      if (microphoneSync) return microphoneSync
      microphoneSync = (async () => {
        try {
          while (active) {
            const target = desiredMicrophoneRef.current
            if (target) {
              await trackRequest(voiceSessionApi.microphone(access.sessionId, versionRef.current, true, false, true)
                .then(value => { applyVersion(value.version); return value }))
              if (!active || !desiredMicrophoneRef.current) continue
              if (!privateCall && isPrivateCallMicrophoneLocked()) {
                desiredMicrophoneRef.current = false
                preserveDesiredRef.current = true
                continue
              }
              await room.localParticipant.setMicrophoneEnabled(true)
            } else {
              await room.localParticipant.setMicrophoneEnabled(false)
            }
            syncMute()
            if (!active || desiredMicrophoneRef.current !== target) continue
            if (room.localParticipant.isMicrophoneEnabled !== target)
              throw new Error('The microphone could not reach the requested state.')
            await trackRequest(voiceSessionApi.microphone(access.sessionId, versionRef.current, target, preserveDesiredRef.current)
              .then(value => { applyVersion(value.version); return value }))
            reportedMicRef.current = target
            if (desiredMicrophoneRef.current === target) break
          }
        } catch (cause) {
          if (!active) return
          desiredMicrophoneRef.current = false
          preserveDesiredRef.current = true
          const conflict = await syncAfterConflict(cause)
          setMuted(true)
          setError(conflict ?? (cause instanceof Error ? cause.message : 'Microphone state could not be confirmed by the server.'))
        }
      })().finally(() => {
        microphoneSync = null
        preserveDesiredRef.current = true
      })
      return microphoneSync
    }
    syncMicrophoneRef.current = scheduleMicrophoneSync
    const reportMic = async () => {
      if (!active || !access?.sessionId || microphoneSync) return
      const enabled = room.localParticipant.isMicrophoneEnabled
      if (reportedMicRef.current === enabled) return
      await scheduleMicrophoneSync(enabled, preserveDesiredRef.current)
    }
    const onTrack = (track: Track) => {
      if (track.kind !== 'audio' || !active) return
      const element = track.attach()
      element.autoplay = true
      element.setAttribute('playsinline', 'true')
      document.body.appendChild(element)
    }
    const onUntrack = (track: Track) => track.detach().forEach(element => element.remove())
    room.on(RoomEvent.ParticipantConnected, updateParticipants)
    room.on(RoomEvent.ParticipantDisconnected, updateParticipants)
    room.on(RoomEvent.TrackSubscribed, onTrack)
    room.on(RoomEvent.TrackUnsubscribed, onUntrack)
    room.on(RoomEvent.TrackMuted, () => { syncMute(); updateParticipants(); void reportMic() })
    room.on(RoomEvent.TrackUnmuted, () => { syncMute(); updateParticipants(); void reportMic() })
    room.on(RoomEvent.LocalTrackPublished, () => { syncMute(); void reportMic() })
    room.on(RoomEvent.LocalTrackUnpublished, () => { syncMute(); void reportMic() })
    room.on(RoomEvent.Reconnecting, () => active && setStatus('reconnecting'))
    const startHeartbeat = () => {
      if (heartbeatTimer || !access.sessionId) return
      heartbeatTimer = window.setInterval(() => {
        void trackRequest(voiceSessionApi.heartbeat(access.sessionId).then(async state => {
          applyVersion(state.version)
          if (!active) return
          if (!privateCall && state.restoreAllowed && !room.localParticipant.isMicrophoneEnabled && !isPrivateCallMicrophoneLocked()) {
          await scheduleMicrophoneSync(true, true)
          }
        }).catch(async () => {
          if (!active) return
          await room.localParticipant.setMicrophoneEnabled(false).catch(() => undefined)
          setError('Voice session expired. Leave and rejoin to continue.')
        }))
      }, 10_000)
    }
    room.on(RoomEvent.Reconnected, () => {
      if (!active) return
      setStatus('connected')
      startHeartbeat()
      if (access?.sessionId) void (async () => {
        try {
          if (microphoneSync) await microphoneSync
          const state = await trackRequest(voiceSessionApi.reconcile(access.sessionId).then(value => { applyVersion(value.version); return value }))
          if (!microphoneSync) reportedMicRef.current = state.microphoneEffective
        } catch (cause) {
          const conflict = await syncAfterConflict(cause)
          if (!conflict && active) setError('Voice session expired. Leave and rejoin to continue.')
          else if (active) setError(conflict)
        }
      })()
    })
    room.on(RoomEvent.Disconnected, () => active && setStatus('disconnected'))
    setStatus('connecting'); setError(null)
    void (async () => {
      try {
        await room.connect(access.liveKitUrl, access.token, { autoSubscribe: true })
        if (!active) { await room.disconnect(); return }
        setStatus('connected')
        updateParticipants()
        if (!privateCall) unregisterMicrophone = registerVoiceRoomMicrophone({
          muteForPrivateCall: async () => {
            if (!room.localParticipant.isMicrophoneEnabled && roomMuteBeforeCall.current === null) roomMuteBeforeCall.current = false
            else if (roomMuteBeforeCall.current === null) roomMuteBeforeCall.current = true
            await scheduleMicrophoneSync(false, true)
          },
          restoreAfterPrivateCall: async () => {
            const shouldRestore = roomMuteBeforeCall.current
            roomMuteBeforeCall.current = null
            if (shouldRestore && !isPrivateCallMicrophoneLocked() && access.sessionId) {
              try {
                const state = await trackRequest(voiceSessionApi.reconcile(access.sessionId).then(value => { applyVersion(value.version); return value }))
                if (active && state.restoreAllowed) {
                  await scheduleMicrophoneSync(true, true)
                }
              } catch { /* Keep the microphone muted when coordinator safety cannot be confirmed. */ }
            }
            syncMute()
          },
        })
        // Preserve the existing join policy, reserving server ownership before publishing.
        const shouldEnable = privateCall || !isPrivateCallMicrophoneLocked()
        if (!active) { await room.disconnect(); return }
        await scheduleMicrophoneSync(shouldEnable, true)
        startHeartbeat()
      } catch (cause) {
        if (!active) return
        const message = cause instanceof Error ? cause.message : 'Could not connect to the voice call.'
        setError(/permission|denied|NotAllowed/i.test(message) ? 'Microphone permission was denied. Allow microphone access and rejoin.' : /device|found|NotFound/i.test(message) ? 'No microphone is available. Connect an audio device and rejoin.' : message)
        setStatus('error')
        await room.disconnect()
      }
    })()
    return () => {
      active = false
      syncMicrophoneRef.current = null
      unregisterMicrophone()
      if (heartbeatTimer) window.clearInterval(heartbeatTimer)
      room.removeAllListeners()
      room.remoteParticipants.forEach(participant => participant.audioTrackPublications.forEach(publication => publication.track?.detach().forEach(element => element.remove())))
      void (async () => {
        try { await room.localParticipant.setMicrophoneEnabled(false) } catch { /* Backend release still verifies the published track. */ }
        while (pendingRequests.size > 0) await Promise.allSettled([...pendingRequests])
        try { await room.disconnect() } catch { /* Continue with server lease cleanup. */ }
        if (access?.sessionId) {
          try {
            await releaseVoiceSession(access.sessionId, versionRef.current)
            if (privateCall) releasePrivateCallMicrophoneLock()
          } catch (cause) {
            console.error('Voice session release failed after retries.', cause)
            if (privateCall) releasePrivateCallMicrophoneLock()
          }
        } else if (privateCall) releasePrivateCallMicrophoneLock()
      })()
      pendingRequestsByRoom.delete(room)
      if (roomRef.current === room) roomRef.current = null
    }
  }, [access, privateCall])

  const toggleMute = useCallback(async () => {
    const room = roomRef.current
    if (!room || status !== 'connected') return
    const enabled = !desiredMicrophoneRef.current
    if (!privateCall && isPrivateCallMicrophoneLocked() && enabled) {
      setMuted(true)
      await syncMicrophoneRef.current?.(false, true)
      return
    }
    setMuted(!enabled)
    setError(null)
    await syncMicrophoneRef.current?.(enabled, false)
  }, [privateCall, status])
  return { status, muted, participants, error, toggleMute }
}
