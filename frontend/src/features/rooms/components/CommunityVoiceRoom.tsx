import { useCallback, useEffect, useRef, useState } from 'react'
import { Mic, MicOff, Phone, PhoneOff, Users } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useVoiceRoom } from '@/features/voice-calls/hooks/useVoiceRoom'
import type { VoiceCallAccess } from '@/features/voice-calls/types'
import { voiceConflictMessage } from '@/features/voice-calls/services/voiceSessionCoordinator'
import { roomService } from '../services/roomService'

export function CommunityVoiceRoom({ communityId, roomId, roomName }: { communityId: string; roomId: string; roomName: string }) {
  const [access, setAccess] = useState<VoiceCallAccess | null>(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const requestPending = useRef(false)
  const didAutoJoin = useRef(false)
  const room = useVoiceRoom(access)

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

  return <Card className="flex min-h-[55vh] min-w-0 flex-col overflow-hidden">
    <header className="flex flex-wrap items-center gap-3 border-b border-border p-4">
      <div className="min-w-0 flex-1"><h1 className="font-semibold">{roomName}</h1><p className="text-xs text-muted-foreground">Community voice room · {status}</p></div>
      {access && <><span className="text-xs text-muted-foreground">Microphone {room.muted ? 'off' : 'on'}</span><Button size="sm" variant="outline" disabled={room.status !== 'connected'} onClick={() => void room.toggleMute()}>{room.muted ? <MicOff size={16}/> : <Mic size={16}/>} {room.muted ? 'Unmute' : 'Mute'}</Button><Button size="sm" variant="outline" onClick={leave}><PhoneOff size={16}/> Leave</Button></>}
      {!access && !pending && <Button size="sm" disabled={pending} onClick={() => void join()}><Phone size={16}/> Rejoin voice room</Button>}
    </header>
    <section className="flex-1 p-5" aria-label="Voice room participants">
      <h2 className="flex items-center gap-2 text-sm font-medium"><Users size={16}/> Participants ({room.participants.length + (access ? 1 : 0)})</h2>
      {access ? <ul className="mt-3 grid gap-2 sm:grid-cols-2">
        <li className="rounded-xl border border-indigo-100 bg-indigo-50/70 p-3 text-sm">You <span className="text-xs text-muted-foreground">· microphone {room.muted ? 'muted' : 'live'}</span></li>
        {room.participants.map(identity => <li key={identity} className="rounded-xl border border-border p-3 text-sm">Member {identity.slice(0, 8)}</li>)}
      </ul> : <p className="mt-3 text-sm text-muted-foreground">{pending ? 'Joining the voice room…' : 'You are not connected to this voice room.'}</p>}
    </section>
    {(error || room.error) && <p role="alert" className="border-t border-border px-4 py-3 text-sm text-rose-700">{room.error ?? error}</p>}
  </Card>
}
