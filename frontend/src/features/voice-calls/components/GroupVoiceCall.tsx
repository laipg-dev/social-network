import { useCallback, useEffect, useState } from 'react'
import { Mic, MicOff, Phone, PhoneOff } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { useAuth } from '@/features/auth/hooks/context'
import { voiceCallService } from '../services/voiceCallService'
import { voiceConflictMessage } from '../services/voiceSessionCoordinator'
import { useVoiceRoom } from '../hooks/useVoiceRoom'
import type { ActiveVoiceCall, VoiceCallAccess } from '../types'

export function GroupVoiceCall({ groupId }: { groupId: string }) {
  const auth = useAuth()
  const [activeCall, setActiveCall] = useState<ActiveVoiceCall | null>(null)
  const [access, setAccess] = useState<VoiceCallAccess | null>(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const room = useVoiceRoom(access)
  const refresh = useCallback(async () => {
    try { setActiveCall(await voiceCallService.active(groupId)) }
    catch { setError('Could not check for an active group call.') }
  }, [groupId])

  useEffect(() => {
    void refresh()
    const timer = window.setInterval(() => { void refresh() }, 8000)
    return () => window.clearInterval(timer)
  }, [refresh])

  const begin = async (kind: 'start' | 'join') => {
    if (pending || access) return
    setPending(true); setError(null)
    try {
      const token = await voiceCallService[kind](groupId)
      setAccess(token)
      await refresh()
    } catch (cause) {
      const message = cause instanceof Error ? cause.message : ''
      setError(voiceConflictMessage(cause) ?? (message.toLowerCase().includes('active call') ? 'A group call is already active. Refresh to join it.' : message.includes('404') ? 'There is no active call to join, or this group is unavailable.' : 'Could not start or join the group call. Check your group access and try again.'))
      await refresh()
    } finally { setPending(false) }
  }

  const leave = async (end: boolean) => {
    if (pending) return
    setPending(true); setError(null)
    try { await voiceCallService[end ? 'end' : 'leave'](groupId); setAccess(null); await refresh() }
    catch { setError(end ? 'Could not end the call. You may not have permission.' : 'Could not leave the call. Try again.') }
    finally { setPending(false) }
  }

  const connected = Boolean(access)
  const status = room.status === 'connecting' ? 'Connecting…' : room.status === 'reconnecting' ? 'Reconnecting…' : room.status === 'connected' ? 'Connected' : room.status === 'error' ? 'Could not connect' : 'Disconnected'
  return <section className="my-3 rounded-xl border border-indigo-100 bg-indigo-50/70 p-3" aria-label="Group voice call">
    {connected ? <div className="flex flex-wrap items-center gap-2">
      <div className="mr-auto min-w-32"><p className="text-sm font-medium text-indigo-950">Voice call · {status}</p><p className="text-xs text-indigo-800">{room.participants.length} remote {room.participants.length === 1 ? 'participant' : 'participants'} · Microphone {room.muted ? 'off' : 'on'}</p></div>
      <Button size="sm" variant="outline" disabled={room.status !== 'connected'} onClick={() => void room.toggleMute()}>{room.muted ? <MicOff size={16}/> : <Mic size={16}/>} {room.muted ? 'Unmute' : 'Mute'}</Button>
      {activeCall?.createdByUserId === auth.user?.userId && <Button size="sm" variant="outline" disabled={pending} onClick={() => void leave(true)}><PhoneOff size={16}/> End call</Button>}
      <Button size="sm" disabled={pending} onClick={() => void leave(false)}><PhoneOff size={16}/> Leave</Button>
    </div> : <div className="flex flex-wrap items-center gap-2">
      <div className="mr-auto"><p className="text-sm font-medium text-indigo-950">{activeCall ? 'Group call in progress' : 'Group voice call'}</p>{activeCall && <p className="text-xs text-indigo-800">{activeCall.participants.length} active {activeCall.participants.length === 1 ? 'participant' : 'participants'}</p>}</div>
      {activeCall ? <Button size="sm" disabled={pending} onClick={() => void begin('join')}><Phone size={16}/>{pending ? 'Joining…' : 'Join call'}</Button> : <Button size="sm" disabled={pending} onClick={() => void begin('start')}><Phone size={16}/>{pending ? 'Starting…' : 'Start call'}</Button>}
    </div>}
    {(error || room.error) && <p role="alert" className="mt-2 text-xs text-rose-700">{room.error ?? error}</p>}
  </section>
}
