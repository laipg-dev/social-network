import { useCallback, useEffect, useRef, useState } from 'react'
import { Mic, MicOff, Phone, PhoneOff, Users } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useAuth } from '@/features/auth/hooks/context'
import { useCommunityManagement } from '@/features/communities/hooks/useCommunities'
import { useVoiceRoom } from '@/features/voice-calls/hooks/useVoiceRoom'
import type { VoiceCallAccess } from '@/features/voice-calls/types'
import { voiceConflictMessage } from '@/features/voice-calls/services/voiceSessionCoordinator'
import { roomService } from '../services/roomService'

export function CommunityVoiceRoom({ communityId, roomId, roomName, permissions = [] }: { communityId: string; roomId: string; roomName: string; permissions?: string[] }) {
  const [access, setAccess] = useState<VoiceCallAccess | null>(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [moderationPending, setModerationPending] = useState<Set<string>>(new Set())
  const requestPending = useRef(false)
  const didAutoJoin = useRef(false)
  const room = useVoiceRoom(access)
  const { user } = useAuth()
  const community = useCommunityManagement(communityId, 'ACTIVE', 1, true, false, false)
  const members = community.members.data?.items ?? []
  const canMuteMembers = permissions.includes('CALL_MUTE_MEMBER')
  const canRemoveMembers = permissions.includes('CALL_REMOVE_MEMBER')

  const join = useCallback(async () => {
    if (requestPending.current || access) return
    requestPending.current = true
    setPending(true)
    setError(null)
    try { setAccess(await roomService.voiceToken(communityId, roomId)) }
    catch (cause) { setError(voiceConflictMessage(cause) ?? ApiFailureMessage(cause)) }
    finally { requestPending.current = false; setPending(false) }
  }, [access, communityId, roomId])

  useEffect(() => { if (!didAutoJoin.current) { didAutoJoin.current = true; void join() } }, [join])

  const leave = () => { setAccess(null); setError(null) }
  const status = pending || room.status === 'connecting' ? 'Connecting' : room.status === 'connected' ? 'Connected' : room.status === 'reconnecting' ? 'Reconnecting' : room.status === 'error' ? 'Connection failed' : 'Disconnected'

  const moderate = async (participantUserId: string, action: 'mute' | 'kick') => {
    if (!participantUserId || participantUserId === user?.userId || moderationPending.has(`${action}:${participantUserId}`)) return
    const key = `${action}:${participantUserId}`
    setModerationPending(current => new Set(current).add(key))
    setError(null)
    try {
      if (action === 'mute') await roomService.voiceMuteMember(communityId, roomId, participantUserId)
      else await roomService.voiceKickMember(communityId, roomId, participantUserId)
    } catch (cause) {
      setError(ApiFailureMessage(cause))
    } finally {
      setModerationPending(current => {
        const next = new Set(current)
        next.delete(key)
        return next
      })
    }
  }

  return <Card className="flex min-h-[55vh] min-w-0 flex-col overflow-hidden">
    <div className="grid flex-1 md:grid-cols-[minmax(0,1fr)_280px]">
      <section className="flex min-h-72 flex-col p-5" aria-label="Community voice call">
        <div className="flex flex-wrap items-start gap-3"><div className="min-w-0 flex-1"><p className="text-xs font-semibold uppercase tracking-wide text-muted-foreground">Community voice</p><h1 className="mt-1 font-semibold">{roomName}</h1><p className="mt-1 text-xs text-muted-foreground">{status}</p></div></div>
        <div className="flex flex-1 items-center justify-center">
          {access ? <div className="flex flex-col items-center gap-4 text-center"><div className={`flex h-24 w-24 items-center justify-center rounded-full ${room.muted ? 'bg-slate-100 text-slate-500' : 'bg-indigo-100 text-indigo-700'}`}>{room.muted ? <MicOff size={38}/> : <Mic size={38}/>}</div><p className="font-medium">{room.muted ? 'Microphone muted' : 'Microphone live'}</p></div> : <p className="text-sm text-muted-foreground">{pending ? 'Connecting to the voice room…' : 'Join to connect your microphone.'}</p>}
        </div>
        {access && <div className="flex flex-wrap justify-center gap-2"><Button size="sm" variant="outline" disabled={room.status !== 'connected'} onClick={() => void room.toggleMute()}>{room.muted ? <MicOff size={16}/> : <Mic size={16}/>} {room.muted ? 'Unmute' : 'Mute'}</Button><Button size="sm" variant="outline" onClick={leave}><PhoneOff size={16}/> Leave</Button></div>}
        {!access && !pending && <div className="flex justify-center"><Button size="sm" disabled={pending} onClick={() => void join()}><Phone size={16}/> Rejoin voice room</Button></div>}
      </section>
      <aside className="border-t border-border p-4 md:border-l md:border-t-0" aria-label="Voice room participants">
        <h2 className="flex items-center gap-2 text-sm font-medium"><Users size={16}/> Participants ({room.participants.length + (access ? 1 : 0)})</h2>
        {access ? <ul className="mt-3 space-y-2">
          <li className="rounded-xl border border-indigo-100 bg-indigo-50/70 p-3 text-sm"><div className="flex items-center gap-2"><span className="min-w-0 flex-1 truncate font-medium">{user?.displayName || user?.username || 'You'}</span><span className="rounded-full bg-indigo-100 px-2 py-0.5 text-xs text-indigo-700">You</span></div><p className="mt-1 text-xs text-muted-foreground">{room.muted ? 'Muted' : 'Mic on'}</p></li>
          {room.participants.map(participant => {
            const member = participant.userId ? members.find(item => item.userId === participant.userId) : undefined
            const label = member?.displayName || member?.username || `Member ${participant.identity.slice(0, 8)}`
            const muteKey = `mute:${participant.userId ?? ''}`
            const kickKey = `kick:${participant.userId ?? ''}`
            const canTarget = Boolean(participant.userId && participant.userId !== user?.userId)
            return <li key={participant.identity} className="rounded-xl border border-border p-3 text-sm">
              <div className="flex items-start gap-2"><span className="min-w-0 flex-1 truncate font-medium">{label}</span>{participant.muted ? <span className="rounded-full bg-slate-100 px-2 py-0.5 text-xs text-slate-600">Muted</span> : <span className="rounded-full bg-emerald-50 px-2 py-0.5 text-xs text-emerald-700">Mic on</span>}</div>
              {canTarget && (canMuteMembers || canRemoveMembers) && <div className="mt-2 flex flex-wrap gap-1">{canMuteMembers && <Button size="sm" variant="ghost" disabled={moderationPending.has(muteKey)} onClick={() => void moderate(participant.userId!, 'mute')}>{moderationPending.has(muteKey) ? 'Muting…' : 'Mute'}</Button>}{canRemoveMembers && <Button size="sm" variant="ghost" disabled={moderationPending.has(kickKey)} onClick={() => void moderate(participant.userId!, 'kick')}>{moderationPending.has(kickKey) ? 'Kicking…' : 'Kick'}</Button>}</div>}
            </li>
          })}
        </ul> : <p className="mt-3 text-sm text-muted-foreground">{pending ? 'Joining the voice room…' : 'You are not connected to this voice room.'}</p>}
      </aside>
    </div>
    {(error || room.error) && <p role="alert" className="border-t border-border px-4 py-3 text-sm text-rose-700">{room.error ?? error}</p>}
  </Card>
}
