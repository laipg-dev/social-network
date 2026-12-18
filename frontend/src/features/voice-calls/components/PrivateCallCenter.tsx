import { useCallback, useEffect, useRef, useState } from 'react'
import { Mic, MicOff, Phone, PhoneOff } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Avatar } from '@/components/ui/Avatar'
import { useAuth } from '@/features/auth/hooks/context'
import { getRealtimeAccessToken } from '@/features/auth/services/session'
import { createRealtimeConnection } from '@/services/signalr/realtime'
import { privateCallService } from '../services/privateCallService'
import type { PrivateCall, PrivateCallAccess } from '../types/privateCalls'
import { useVoiceRoom } from '../hooks/useVoiceRoom'
import { activatePrivateCallMicrophoneLock, releasePrivateCallMicrophoneLock } from '../services/voiceSessionCoordinator'

type StartCallDetail = { conversationId: string }
const terminal = new Set(['REJECTED', 'CANCELLED', 'ENDED', 'MISSED', 'FAILED'])
const getErrorMessage = (cause: unknown, fallback: string) => {
  if (cause && typeof cause === 'object' && 'message' in cause && typeof cause.message === 'string' && cause.message.trim())
    return cause.message
  return cause instanceof Error && cause.message ? cause.message : fallback
}

export function PrivateCallCenter() {
  const { user } = useAuth()
  const [call, setCall] = useState<PrivateCall | null>(null)
  const [access, setAccess] = useState<PrivateCallAccess | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [elapsed, setElapsed] = useState(0)
  const tokenInFlight = useRef(false)
  const actionInFlight = useRef(false)
  const accessRef = useRef<PrivateCallAccess | null>(null)
  const connectedSent = useRef<string | null>(null)
  const disconnectedEnded = useRef<string | null>(null)
  const room = useVoiceRoom(access, true)

  const updateAccess = useCallback((value: PrivateCallAccess | null) => {
    accessRef.current = value
    setAccess(value)
  }, [])

  const sync = useCallback(async () => {
    try {
      const latest = await privateCallService.active()
      setCall(latest)
      if (!latest || terminal.has(latest.status)) { updateAccess(null); return }
      if (latest.status !== 'RINGING' && !accessRef.current && !actionInFlight.current && !tokenInFlight.current) {
        tokenInFlight.current = true
        try {
          await activatePrivateCallMicrophoneLock()
          if (actionInFlight.current) return
          updateAccess(await privateCallService.token(latest.callId))
        }
        catch (cause) { releasePrivateCallMicrophoneLock(); throw cause }
        finally { tokenInFlight.current = false }
      }
    } catch { /* Reconnect/poll will retry; backend remains the state source. */ }
  }, [updateAccess])

  useEffect(() => { void sync() }, [sync])
  useEffect(() => {
    if (!user?.userId) return
    let active = true
    const connection = createRealtimeConnection({ getAccessToken: getRealtimeAccessToken })
    const events = ['PrivateCallIncoming', 'PrivateCallStateChanged', 'PrivateCallConnecting', 'PrivateCallConnected', 'PrivateCallRejected', 'PrivateCallCancelled', 'PrivateCallEnded', 'PrivateCallMissed', 'PrivateCallFailed']
    const refresh = () => { if (active) void sync() }
    events.forEach(name => connection.on(name, refresh))
    let timer = 0
    const schedulePoll = () => {
      if (!active) return
      if (timer) window.clearInterval(timer)
      timer = window.setInterval(refresh, connection.state === 'Connected' ? 30_000 : 5_000)
    }
    connection.onreconnected(() => { refresh(); schedulePoll() })
    connection.onclose(() => { if (active) { setTimeout(refresh, 1500); schedulePoll() } })
    schedulePoll()
    void (async () => { try { if (await getRealtimeAccessToken()) await connection.start() } catch { /* Polling remains the recovery path. */ } finally { refresh(); schedulePoll() } })()
    return () => { active = false; if (timer) window.clearInterval(timer); events.forEach(name => connection.off(name, refresh)); void connection.stop() }
  }, [user?.userId, sync])

  useEffect(() => {
    const begin = (event: Event) => {
      const conversationId = (event as CustomEvent<StartCallDetail>).detail?.conversationId
      if (!conversationId || busy || call) return
      setBusy(true); setError(null)
      void privateCallService.start(conversationId).then(startedCall => { setCall(startedCall); return sync() }).catch(cause => {
        setError(getErrorMessage(cause, 'Could not start the call.'))
      }).finally(() => setBusy(false))
    }
    window.addEventListener('private-call:start', begin)
    return () => window.removeEventListener('private-call:start', begin)
  }, [busy, call, sync])

  useEffect(() => {
    if (room.status !== 'connected' || !call || connectedSent.current === call.callId) return
    connectedSent.current = call.callId
    void privateCallService.connected(call.callId).then(setCall).catch(() => undefined)
  }, [room.status, call])

  useEffect(() => {
    if (!call || !['CONNECTING', 'CONNECTED'].includes(call.status) || !['disconnected', 'error'].includes(room.status)
      || (room.status !== 'error' && connectedSent.current !== call.callId) || disconnectedEnded.current === call.callId) return
    disconnectedEnded.current = call.callId
    void privateCallService.end(call.callId).then(() => { updateAccess(null); void sync() }).catch(() => undefined)
  }, [room.status, call, sync, updateAccess])

  useEffect(() => {
    if (!call?.connectedAt) { setElapsed(0); return }
    const update = () => setElapsed(Math.max(0, Math.floor((Date.now() - new Date(call.connectedAt!).getTime()) / 1000)))
    update(); const timer = window.setInterval(update, 1000); return () => window.clearInterval(timer)
  }, [call?.connectedAt])

  const act = async (action: 'accept' | 'reject' | 'cancel' | 'end') => {
    if (!call || busy) return
    setBusy(true); setError(null)
    try {
      actionInFlight.current = true
      if (action === 'accept') {
        await activatePrivateCallMicrophoneLock()
        const granted = await privateCallService.accept(call.callId)
        updateAccess(granted)
        try { setCall(await privateCallService.get(call.callId)) } catch { setCall({ ...call, status: 'CONNECTING' }) }
      }
      else { await privateCallService[action](call.callId); updateAccess(null); await sync() }
    } catch (cause) { if (action === 'accept' && !accessRef.current) releasePrivateCallMicrophoneLock(); setError(getErrorMessage(cause, 'The call action failed.')); await sync() }
    finally { actionInFlight.current = false; setBusy(false) }
  }

  if (!user) return null
  const isCaller = call?.callerId === user.userId
  const title = call?.otherUser.displayName || call?.otherUser.username || 'Private call'
  const duration = `${Math.floor(elapsed / 60).toString().padStart(2, '0')}:${(elapsed % 60).toString().padStart(2, '0')}`
  const show = Boolean(call || error)
  return <>
    {show && <aside role="dialog" aria-label="Private audio call" className="fixed bottom-4 right-4 z-[60] w-[min(24rem,calc(100vw-2rem))] rounded-2xl border border-indigo-100 bg-white p-4 shadow-2xl">
      {call && <div className="flex items-center gap-3"><Avatar src={call.otherUser.avatarUrl ?? undefined} alt={title} className="size-12"/><div className="min-w-0 flex-1"><p className="truncate font-semibold">{title}</p><p className="text-sm text-muted-foreground">{call.status === 'RINGING' ? (isCaller ? 'Calling…' : 'Incoming audio call') : call.status === 'CONNECTING' ? 'Connecting…' : call.status === 'CONNECTED' ? `In call · ${duration}` : call.status[0] + call.status.slice(1).toLowerCase()}</p>{call.status !== 'RINGING' && room.status !== 'disconnected' && <p className="text-xs text-muted-foreground">{room.status === 'connected' ? 'Audio connected' : room.status === 'reconnecting' ? 'Reconnecting audio…' : room.status === 'error' ? room.error : 'Connecting audio…'}</p>}</div></div>}
      {call?.status === 'RINGING' && <div className="mt-4 flex justify-end gap-2">{isCaller ? <Button variant="outline" disabled={busy} onClick={() => void act('cancel')}><PhoneOff size={16}/>Cancel</Button> : <><Button variant="outline" disabled={busy} onClick={() => void act('reject')}><PhoneOff size={16}/>Decline</Button><Button disabled={busy} onClick={() => void act('accept')}><Phone size={16}/>Accept</Button></>}</div>}
      {call && ['CONNECTING', 'CONNECTED'].includes(call.status) && <div className="mt-4 flex justify-end gap-2"><Button variant="outline" disabled={room.status !== 'connected'} onClick={() => void room.toggleMute()}>{room.muted ? <MicOff size={16}/> : <Mic size={16}/>} {room.muted ? 'Unmute' : 'Mute'}</Button><Button className="bg-rose-600 hover:bg-rose-700" disabled={busy} onClick={() => void act('end')}><PhoneOff size={16}/>End call</Button></div>}
      {(error || room.error) && <p role="alert" className="mt-3 text-sm text-rose-600">{error || room.error}</p>}
    </aside>}
    {!call && error && <div role="alert" className="fixed bottom-4 right-4 z-[60] rounded-xl border bg-white p-3 text-sm text-rose-600 shadow-lg">{error}</div>}
  </>
}
