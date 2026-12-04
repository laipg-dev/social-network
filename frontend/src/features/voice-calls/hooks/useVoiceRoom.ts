import { useCallback, useEffect, useRef, useState } from 'react'
import { RoomEvent, type Room, type Track } from 'livekit-client'
import { liveKitRoomFactory } from '@/services/livekit'
import type { VoiceCallAccess } from '../types'
import { isPrivateCallMicrophoneLocked, registerVoiceRoomMicrophone, releasePrivateCallMicrophoneLock, releaseVoiceSession, voiceConflictMessage, voiceSessionApi } from '../services/voiceSessionCoordinator'

export type VoiceRoomStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected' | 'error'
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
  const [participants, setParticipants] = useState<string[]>([])
  const [error, setError] = useState<string | null>(null)
  const roomRef = useRef<Room | null>(null)
  const pendingRequestsRef = useRef(new Map<Room, Set<Promise<unknown>>>())
  const roomMuteBeforeCall = useRef<boolean | null>(null)
  const versionRef = useRef(access?.version ?? 0)
  const reportedMicRef = useRef<boolean | null>(null)
  const reportInFlightRef = useRef(false)
  const reportMicRef = useRef<(() => Promise<void>) | null>(null)
  const preserveDesiredRef = useRef(true)
  const sessionIdRef = useRef(access?.sessionId)
  sessionIdRef.current = access?.sessionId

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
    roomRef.current = room
    const updateParticipants = () => { if (active) setParticipants(Array.from(room.remoteParticipants.values(), participant => participant.identity)) }
    const syncMute = () => { if (active) setMuted(!room.localParticipant.isMicrophoneEnabled) }
    const syncAfterConflict = async (cause: unknown) => {
      const message = voiceConflictMessage(cause)
      if (!message) return null
      await room.localParticipant.setMicrophoneEnabled(false).catch(() => undefined)
      syncMute()
      reportedMicRef.current = null
      if (access.sessionId) {
        try {
          const state = await trackRequest(voiceSessionApi.reconcile(access.sessionId).then(value => { versionRef.current = value.version; return value }))
          if (!state.microphoneEffective) reportedMicRef.current = false
        } catch { /* Keep the local microphone off if the server cannot reconcile this conflict. */ }
      }
      return message
    }
    const reportMic = async () => {
      if (!active || !access?.sessionId || reportInFlightRef.current) return
      const enabled = room.localParticipant.isMicrophoneEnabled
      if (reportedMicRef.current === enabled) return
      reportInFlightRef.current = true
      try {
        await trackRequest(voiceSessionApi.microphone(access.sessionId, versionRef.current, enabled, preserveDesiredRef.current)
          .then(value => { versionRef.current = value.version; return value }))
        reportedMicRef.current = enabled
      } catch (cause) {
        reportedMicRef.current = null
        const conflict = await syncAfterConflict(cause)
        if (!conflict && enabled) await room.localParticipant.setMicrophoneEnabled(false).catch(() => undefined)
        setError(conflict ?? (cause instanceof Error ? cause.message : 'Microphone state could not be confirmed by the server.'))
      } finally { reportInFlightRef.current = false }
    }
    reportMicRef.current = reportMic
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
    room.on(RoomEvent.TrackMuted, () => { syncMute(); void reportMic() })
    room.on(RoomEvent.TrackUnmuted, () => { syncMute(); void reportMic() })
    room.on(RoomEvent.LocalTrackPublished, () => { syncMute(); void reportMic() })
    room.on(RoomEvent.LocalTrackUnpublished, () => { syncMute(); void reportMic() })
    room.on(RoomEvent.Reconnecting, () => active && setStatus('reconnecting'))
    const startHeartbeat = () => {
      if (heartbeatTimer || !access.sessionId) return
      heartbeatTimer = window.setInterval(() => {
        void trackRequest(voiceSessionApi.heartbeat(access.sessionId).then(async state => {
          versionRef.current = state.version
          if (!active) return
          if (!privateCall && state.restoreAllowed && !room.localParticipant.isMicrophoneEnabled && !isPrivateCallMicrophoneLocked()) {
            await room.localParticipant.setMicrophoneEnabled(true)
            await reportMic()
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
      if (access?.sessionId) void trackRequest(voiceSessionApi.reconcile(access.sessionId).then(state => { versionRef.current = state.version; reportedMicRef.current = state.microphoneEffective }).catch(async cause => { const conflict = await syncAfterConflict(cause); if (!conflict && active) { await room.localParticipant.setMicrophoneEnabled(false).catch(() => undefined); setError('Voice session expired. Leave and rejoin to continue.') } else if (active) setError(conflict) }))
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
            await room.localParticipant.setMicrophoneEnabled(false)
            syncMute()
          },
          restoreAfterPrivateCall: async () => {
            const shouldRestore = roomMuteBeforeCall.current
            roomMuteBeforeCall.current = null
            if (shouldRestore && !isPrivateCallMicrophoneLocked() && access.sessionId) {
              try {
                const state = await trackRequest(voiceSessionApi.reconcile(access.sessionId).then(value => { versionRef.current = value.version; return value }))
                if (active && state.restoreAllowed) {
                  await room.localParticipant.setMicrophoneEnabled(true)
                  await reportMic()
                }
              } catch { /* Keep the microphone muted when coordinator safety cannot be confirmed. */ }
            }
            syncMute()
          },
        })
        // Preserve the existing join policy, reserving server ownership before publishing.
        const shouldEnable = privateCall || !isPrivateCallMicrophoneLocked()
        if (shouldEnable) {
          await trackRequest(voiceSessionApi.microphone(access.sessionId, versionRef.current, true, true, true)
            .then(value => { versionRef.current = value.version; return value }))
        }
        if (!active) { await room.disconnect(); return }
        await room.localParticipant.setMicrophoneEnabled(shouldEnable)
        if (active) setMuted(!room.localParticipant.isMicrophoneEnabled)
        reportedMicRef.current = null
        await reportMic()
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
      reportMicRef.current = null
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
    const pendingRequests = pendingRequestsRef.current.get(room) ?? new Set<Promise<unknown>>()
      try {
        if (!privateCall && isPrivateCallMicrophoneLocked()) { await room.localParticipant.setMicrophoneEnabled(false); setMuted(true); return }
        preserveDesiredRef.current = false
        if (muted) {
          await trackVoiceRequest(pendingRequests, voiceSessionApi.microphone(sessionIdRef.current!, versionRef.current, true, false, true)
            .then(value => { versionRef.current = value.version; return value }))
        }
        if (roomRef.current !== room) return
        await room.localParticipant.setMicrophoneEnabled(muted)
        setMuted(!room.localParticipant.isMicrophoneEnabled)
        await reportMicRef.current?.()
      }
    catch (cause) {
      const conflict = voiceConflictMessage(cause)
      if (room.localParticipant.isMicrophoneEnabled) await room.localParticipant.setMicrophoneEnabled(false).catch(() => undefined)
      if (conflict && sessionIdRef.current) {
        try {
          const state = await trackVoiceRequest(pendingRequests, voiceSessionApi.reconcile(sessionIdRef.current)
            .then(value => { versionRef.current = value.version; return value }))
          reportedMicRef.current = state.microphoneEffective ? null : false
        } catch { /* Keep the local microphone off if reconciliation is unavailable. */ }
      }
      setError(conflict ?? (cause instanceof Error ? cause.message : 'Could not change microphone state.'))
    }
    finally { preserveDesiredRef.current = true }
  }, [muted, privateCall, status])
  return { status, muted, participants, error, toggleMute }
}
