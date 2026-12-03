import { useCallback, useEffect, useRef, useState } from 'react'
import { RoomEvent, type Room, type Track } from 'livekit-client'
import { liveKitRoomFactory } from '@/services/livekit'
import type { VoiceCallAccess } from '../types'
import { isPrivateCallMicrophoneLocked, registerVoiceRoomMicrophone } from '../services/voiceSessionCoordinator'

export type VoiceRoomStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected' | 'error'
export function useVoiceRoom(access: VoiceCallAccess | null, privateCall = false) {
  const [status, setStatus] = useState<VoiceRoomStatus>('disconnected')
  const [muted, setMuted] = useState(false)
  const [participants, setParticipants] = useState<string[]>([])
  const [error, setError] = useState<string | null>(null)
  const roomRef = useRef<Room | null>(null)
  const roomMuteBeforeCall = useRef<boolean | null>(null)

  useEffect(() => {
    if (!access) return
    let active = true
    let unregisterMicrophone: () => void = () => {}
    const room = liveKitRoomFactory.create({ adaptiveStream: true, dynacast: true })
    roomRef.current = room
    const updateParticipants = () => { if (active) setParticipants(Array.from(room.remoteParticipants.values(), participant => participant.identity)) }
    const syncMute = () => { if (active) setMuted(!room.localParticipant.isMicrophoneEnabled) }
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
    room.on(RoomEvent.TrackMuted, syncMute)
    room.on(RoomEvent.TrackUnmuted, syncMute)
    room.on(RoomEvent.LocalTrackPublished, syncMute)
    room.on(RoomEvent.LocalTrackUnpublished, syncMute)
    room.on(RoomEvent.Reconnecting, () => active && setStatus('reconnecting'))
    room.on(RoomEvent.Reconnected, () => active && setStatus('connected'))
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
            if (shouldRestore && !isPrivateCallMicrophoneLocked()) await room.localParticipant.setMicrophoneEnabled(true)
            syncMute()
          },
        })
        // Preserve the existing join behavior, but never publish if another tab has an active call.
        await room.localParticipant.setMicrophoneEnabled(privateCall || !isPrivateCallMicrophoneLocked())
        if (active) setMuted(!room.localParticipant.isMicrophoneEnabled)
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
      unregisterMicrophone()
      room.removeAllListeners()
      room.remoteParticipants.forEach(participant => participant.audioTrackPublications.forEach(publication => publication.track?.detach().forEach(element => element.remove())))
      void room.localParticipant.setMicrophoneEnabled(false).catch(() => undefined)
      void room.disconnect()
      if (roomRef.current === room) roomRef.current = null
    }
  }, [access, privateCall])

  const toggleMute = useCallback(async () => {
    const room = roomRef.current
    if (!room || status !== 'connected') return
      try { if (!privateCall && isPrivateCallMicrophoneLocked()) { await room.localParticipant.setMicrophoneEnabled(false); setMuted(true); return }; await room.localParticipant.setMicrophoneEnabled(muted); setMuted(!room.localParticipant.isMicrophoneEnabled) }
    catch (cause) { setError(cause instanceof Error ? cause.message : 'Could not change microphone state.') }
  }, [muted, privateCall, status])
  return { status, muted, participants, error, toggleMute }
}
