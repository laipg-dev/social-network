import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { ArrowLeft, Hash, Pin, Search, Send, ThumbsUp, X } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Input } from '@/components/ui/Input'
import { Textarea } from '@/components/ui/Textarea'
import { ErrorState } from '@/components/feedback/ErrorState'
import { useAuth } from '@/features/auth/hooks/context'
import { useRoomRealtime } from '../hooks/useRoomRealtime'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useRoom, useRoomMessages, useRoomPins, useRoomSearch, useRooms, useRoomMessageActions, useUnreadCount } from '../hooks/useRooms'
import type { Room, RoomMessage } from '../types'
import { RoomAdministration } from '../components/RoomAdministration'
import { CommunityVoiceRoom } from '../components/CommunityVoiceRoom'
import { canCreateRoomMessage, canReactToRoomMessage } from '../utils/messagePermissions'

export function CommunityRooms({ communityId, permissions = [] }: { communityId: string; permissions?: string[] }) {
  const rooms = useRooms(communityId)
  if (rooms.isLoading) return <Card className="p-5"><p role="status" className="text-sm text-muted-foreground">Loading rooms…</p></Card>
  if (rooms.isError) return <Card><ErrorState message="Rooms could not be loaded." onRetry={() => void rooms.refetch()} /></Card>
  const visible = rooms.data ?? []
  return <><Card className="p-5"><h2 className="font-semibold">Rooms</h2>{visible.filter(room => room.status === 'ACTIVE').length ? <div className="mt-3 flex flex-wrap gap-2">{visible.filter(room => room.status === 'ACTIVE').map(room => <Link key={room.id} to={`/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(room.id)}`}><Button size="sm" variant="outline"><Hash size={14}/>{room.name}</Button></Link>)}</div> : <p className="mt-2 text-sm text-muted-foreground">No active rooms are available to you.</p>}</Card>{permissions.some(x => ['ROOM_CREATE','ROOM_MANAGE','ROOM_MEMBER_VIEW','ROOM_MEMBER_MANAGE'].includes(x)) && <RoomAdministration communityId={communityId} rooms={visible} permissions={permissions}/>}</>
}

export function CommunityRoomPage() {
  const { communityId = '', roomId = '' } = useParams()
  const navigate = useNavigate()
  const room = useRoom(communityId, roomId)
  const rooms = useRooms(communityId)
  if (room.isLoading) return <p role="status" className="p-8 text-center text-sm text-muted-foreground">Loading room…</p>
  if (room.isError || !room.data) return <div className="mx-auto max-w-4xl"><Card><ErrorState message="This room could not be loaded. It may be private or unavailable to your account." onRetry={() => void room.refetch()} /></Card></div>
  if (room.data.status !== 'ACTIVE') return <div className="mx-auto max-w-4xl space-y-4"><Link to={`/communities/${encodeURIComponent(communityId)}`} className="inline-flex items-center gap-2 text-sm text-primary"><ArrowLeft size={16}/> Back to community</Link><Card className="p-6"><h1 className="font-semibold">{room.data.name} is closed</h1><p className="mt-2 text-sm text-muted-foreground">This room is inactive and is not available in room navigation.</p></Card></div>
  return <div className="mx-auto max-w-5xl space-y-4"><Link to={`/communities/${encodeURIComponent(communityId)}`} className="inline-flex items-center gap-2 text-sm text-primary"><ArrowLeft size={16}/> Back to community</Link><div className="grid min-h-0 gap-4 md:grid-cols-[200px_minmax(0,1fr)]"><Card className="p-3"><p className="px-2 py-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">Rooms</p>{rooms.data?.filter(x => x.status === 'ACTIVE').map(item => <Link key={item.id} to={`/communities/${encodeURIComponent(communityId)}/rooms/${encodeURIComponent(item.id)}`} className={`flex items-center gap-2 rounded-lg px-2 py-2 text-sm ${item.id === roomId ? 'bg-secondary font-medium' : 'text-muted-foreground hover:bg-secondary'}`}><Hash size={14}/><span className="truncate">{item.name}</span></Link>)}</Card>{room.data.type === 'VOICE' ? <CommunityVoiceRoom key={roomId} communityId={communityId} roomId={roomId} roomName={room.data.name} permissions={room.data.myPermissions}/> : <RoomChat key={roomId} room={room.data} onMissing={() => navigate(`/communities/${encodeURIComponent(communityId)}`)}/>}</div></div>
}

function RoomChat({ room }: { room: Room; onMissing: () => void }) {
  const { user } = useAuth()
  const realtime = useRoomRealtime(room.id, Boolean(user), user?.userId ?? null)
  const realtimeStatus = realtime.status
  const aiTyping = realtime.aiTyping
  const history = useRoomMessages(room.id)
  const actions = useRoomMessageActions(room.id)
  const unread = useUnreadCount(room.id)
  const [draft, setDraft] = useState('')
  const [reply, setReply] = useState<RoomMessage | null>(null)
  const [editing, setEditing] = useState<RoomMessage | null>(null)
  const [error, setError] = useState('')
  const [searchValue, setSearchValue] = useState('')
  const [searchOpen, setSearchOpen] = useState(false)
  const [showPins, setShowPins] = useState(false)
  const pins = useRoomPins(room.id, showPins)
  const search = useRoomSearch(room.id, searchValue, searchOpen)
  const scrollRef = useRef<HTMLDivElement>(null)
  const latestMessage = history.data?.pages[0]?.items[0]
  const latestId = latestMessage?.id
  const didMark = useRef<string | null>(null)
  const previousPageCount = useRef(0)
  const pendingScroll = useRef<{ height: number; top: number } | null>(null)
  const reactionInFlight = useRef(new Set<string>())
  const markRead = actions.markRead.mutate
  const pageCount = history.data?.pages.length ?? 0
  useEffect(() => {
    if (!history.data) return
    if (didMark.current === null) {
      didMark.current = latestId ?? ''
      if (latestId) markRead(latestId)
      return
    }
    if (!latestId || didMark.current === latestId) return
    let hasUnreadIncomingMessage = false
    let readMarkerFound = didMark.current === ''
    for (const message of history.data.pages.flatMap(page => page.items)) {
      if (message.id === didMark.current) { readMarkerFound = true; break }
      if (message.senderId !== user?.userId) hasUnreadIncomingMessage = true
    }
    didMark.current = latestId
    if (latestMessage?.senderId !== user?.userId || hasUnreadIncomingMessage || !readMarkerFound) markRead(latestId)
  }, [history.data, latestId, latestMessage?.senderId, markRead, user?.userId])
  useEffect(() => {
    const container = scrollRef.current
    if (!container) return
    if (pendingScroll.current) { const previous = pendingScroll.current; container.scrollTop = previous.top + container.scrollHeight - previous.height; pendingScroll.current = null }
    else if (pageCount === 1 && previousPageCount.current === 0) container.scrollTop = container.scrollHeight
    previousPageCount.current = pageCount
  }, [pageCount])
  const messages = useMemo(() => (history.data?.pages.flatMap(page => page.items) ?? []).slice().reverse(), [history.data])
  const pinnedIds = useMemo(() => new Set((pins.data ?? []).map(message => message.id)), [pins.data])
  const canSend = canCreateRoomMessage(room.type, room.myPermissions)
  const canReact = canReactToRoomMessage(room.type)
  const canEdit = room.myPermissions.includes('MESSAGE_SEND')
  const canPin = room.myPermissions.includes('MESSAGE_PIN')
  const submit = async (event: FormEvent) => { event.preventDefault(); const content = draft.trim(); if (!content || actions.send.isPending || actions.edit.isPending) return; setError(''); try { if (editing) await actions.edit.mutateAsync({ messageId: editing.id, content }); else await actions.send.mutateAsync({ content, replyToMessageId: reply?.id }); setDraft(''); setReply(null); setEditing(null); requestAnimationFrame(() => { if (scrollRef.current) scrollRef.current.scrollTop = scrollRef.current.scrollHeight }) } catch (e) { setError(ApiFailureMessage(e)) } }
  const beginEdit = (message: RoomMessage) => { setEditing(message); setReply(null); setDraft(message.content ?? '') }
  const toggleReaction = async (message: RoomMessage) => {
    if (reactionInFlight.current.has(message.id)) return
    reactionInFlight.current.add(message.id)
    setError('')
    const nextType = message.myReaction === 'LIKE' ? null : 'LIKE'
    try { await actions.react.mutateAsync({ messageId: message.id, nextType }) }
    catch (e) { setError(ApiFailureMessage(e)) }
    finally { reactionInFlight.current.delete(message.id) }
  }
  const togglePin = async (message: RoomMessage) => { setError(''); try { if (pinnedIds.has(message.id)) await actions.unpin.mutateAsync(message.id); else await actions.pin.mutateAsync(message.id) } catch (e) { setError(ApiFailureMessage(e)) } }
  const deleteMessage = async (message: RoomMessage) => { if (!window.confirm('Delete this message?')) return; setError(''); try { await actions.delete.mutateAsync(message.id) } catch (e) { setError(ApiFailureMessage(e)) } }
  const realtimeLabel = { connecting: 'Connecting', connected: 'Live', reconnecting: 'Reconnecting', disconnected: 'Realtime unavailable' }[realtimeStatus]
  return <Card className="flex h-[calc(100dvh-220px)] min-h-[360px] max-h-[900px] min-w-0 flex-col overflow-hidden"><header className="shrink-0 flex flex-wrap items-center gap-3 border-b border-border p-4"><Hash className="text-muted-foreground" size={18}/><div className="min-w-0 flex-1"><h1 className="font-semibold">{room.name}<span className="ml-2 rounded-full bg-slate-100 px-2 py-0.5 text-[10px] font-medium text-muted-foreground">{room.type}</span></h1>{room.description && <p className="truncate text-xs text-muted-foreground">{room.description}</p>}</div><span role="status" className="text-xs text-muted-foreground">{realtimeLabel}</span><span className="text-xs text-muted-foreground">{unread.data ?? 0} unread</span><Button size="sm" variant="outline" onClick={() => setShowPins(!showPins)}><Pin size={14}/> Pins</Button><Button size="sm" variant="outline" onClick={() => setSearchOpen(!searchOpen)}><Search size={14}/> Search</Button></header>
  {searchOpen && <form className="shrink-0 flex gap-2 border-b border-border p-3" onSubmit={e => { e.preventDefault(); void search.refetch() }}><Input value={searchValue} minLength={2} onChange={e => setSearchValue(e.target.value)} placeholder="Search messages (2+ characters)"/><Button size="sm" disabled={searchValue.trim().length < 2}><Search size={14}/></Button></form>}
  <div ref={scrollRef} className="min-h-0 flex-1 space-y-3 overflow-y-auto p-4" aria-label="Room message history">{showPins && <section className="shrink-0 border-b border-border bg-slate-50 p-3"><h2 className="mb-2 text-xs font-semibold uppercase text-muted-foreground">Pinned messages</h2>{pins.isLoading ? <p className="text-sm">Loading pins…</p> : pins.isError ? <p className="text-sm text-red-600">Pins are unavailable.</p> : pins.data?.length ? pins.data.map(message => <p key={message.id} className="truncate py-1 text-sm" title={message.content ?? undefined}>{message.content || (message.attachmentIds.length ? 'Message with attachments' : 'Message with no text')} · {new Date(message.createdAt).toLocaleString()}</p>) : <p className="text-sm text-muted-foreground">No pinned messages.</p>}</section>}{history.isLoading ? <p role="status" className="py-12 text-center text-sm text-muted-foreground">Loading messages…</p> : history.isError ? <ErrorState message="Message history could not be loaded." onRetry={() => void history.refetch()}/> : <>{history.hasNextPage && <div className="text-center"><Button size="sm" variant="outline" disabled={history.isFetchingNextPage} onClick={() => { if (scrollRef.current) pendingScroll.current = { height: scrollRef.current.scrollHeight, top: scrollRef.current.scrollTop }; void history.fetchNextPage() }}>{history.isFetchingNextPage ? 'Loading…' : 'Load older messages'}</Button></div>}{!messages.length ? <p className="py-12 text-center text-sm text-muted-foreground">No messages yet. Start the conversation.</p>   : messages.map(message => <MessageRow key={message.id} message={message} own={!message.isAiBot && message.senderId === user?.userId} canReply={canSend} canEdit={canEdit} canReact={canReact} reactionPending={actions.react.isPending && actions.react.variables?.messageId === message.id} canDeleteAny={room.myPermissions.includes('MESSAGE_DELETE_ANY')} canDeleteOwn={room.myPermissions.includes('MESSAGE_DELETE_OWN')} canPin={canPin} pinned={pinnedIds.has(message.id)} onReply={() => { setReply(message); setEditing(null); }} onEdit={() => beginEdit(message)} onDelete={() => void deleteMessage(message)} onReact={() => void toggleReaction(message)} onPin={() => void togglePin(message)}/>)}</>}</div>
  {error && <p role="alert" className="px-4 pb-2 text-sm text-red-600">{error}</p>}
  {aiTyping && room.isAiEnabled && <p role="status" className="px-4 pb-2 text-sm text-indigo-700">AI Thư ký đang trả lời…</p>}
  {(reply || editing) && <div className="shrink-0 flex min-w-0 items-center gap-2 bg-secondary/60 px-4 py-2 text-xs"><span className="min-w-0 flex-1 truncate" title={editing ? editing.content ?? undefined : reply?.content ?? undefined}>{editing ? 'Editing message' : `Replying to ${reply?.senderName || 'Original author'}`}: {editing ? editing.content : reply?.content ?? (reply?.attachmentIds.length ? 'Message with attachments' : 'Message unavailable')}</span><Button size="icon" variant="ghost" aria-label="Cancel reply or edit" onClick={() => { setReply(null); setEditing(null); setDraft('') }}><X size={15}/></Button></div>}
  {draft.trim().startsWith('@') && !draft.trim().startsWith('@AI') && <div className="shrink-0 border-t border-border px-4 py-1"><button type="button" className="rounded-lg bg-indigo-50 px-2 py-1 text-xs font-medium text-indigo-700" onClick={() => setDraft('@AI ')}>@AI — hỏi thư ký nhóm</button></div>}
  <form onSubmit={submit} className="shrink-0 flex items-end gap-2 border-t border-border p-3 sm:p-4">{canSend ? <><Textarea rows={2} maxLength={5000} value={draft} onChange={e => setDraft(e.target.value)} placeholder={editing ? 'Edit your message' : room.type === 'ANNOUNCEMENT' ? 'Write an announcement…' : draft.trim().startsWith('@') ? '@AI Tóm tắt cuộc trò chuyện gần đây.' : 'Write a message…'} className="min-h-[48px] resize-y"/><Button type="submit" aria-label={editing ? 'Save message' : room.type === 'ANNOUNCEMENT' ? 'Send announcement' : 'Send message'} disabled={!draft.trim() || actions.send.isPending || actions.edit.isPending}><Send size={16}/><span className="hidden sm:inline">{actions.send.isPending || actions.edit.isPending ? 'Sending…' : editing ? 'Save' : room.type === 'ANNOUNCEMENT' ? 'Publish' : 'Send'}</span></Button></> : <p className="py-3 text-sm text-muted-foreground">{room.type === 'ANNOUNCEMENT' ? 'You can read announcements but do not have permission to publish.' : 'You do not have permission to send messages in this room.'}</p>}</form>
  </Card>
}

function MessageRow({ message, own, canReply, canEdit, canReact, reactionPending, canDeleteOwn, canDeleteAny, canPin, pinned, onReply, onEdit, onDelete, onReact, onPin }: { message: RoomMessage; own: boolean; canReply: boolean; canEdit: boolean; canReact: boolean; reactionPending: boolean; canDeleteOwn: boolean; canDeleteAny: boolean; canPin: boolean; pinned: boolean; onReply: () => void; onEdit: () => void; onDelete: () => void; onReact: () => void; onPin: () => void }) {
  const liked = message.myReaction === 'LIKE'
  return (
    <article className={`group max-w-[95%] rounded-2xl px-3 py-2 ${message.isAiBot ? 'border border-indigo-200 bg-indigo-50' : own ? 'ml-auto bg-indigo-50' : 'bg-slate-50'}`}>
      <div className="flex items-center gap-2 text-xs text-muted-foreground">
        <strong className="text-foreground">{message.isAiBot ? 'AI Thư ký' : own ? 'You' : message.senderName || 'Unknown member'}</strong>
        <time dateTime={message.createdAt}>{new Date(message.createdAt).toLocaleString()}</time>
        {message.updatedAt && <span>(edited)</span>}
        {pinned && <Pin size={12}/>}
      </div>
      {message.replyToMessageId && <p className="mt-1 line-clamp-2 break-words text-xs text-muted-foreground" title={message.replyToContent ?? undefined}>Reply to {message.replyToSenderName || 'Original author'} · {message.replyToContent ?? (message.replyToHasAttachments ? 'Message with attachments' : 'Original message unavailable')}</p>}
      <p className="mt-1 whitespace-pre-wrap break-words text-sm">{message.content || (message.attachmentIds.length ? 'Message with attachments' : 'This message has no visible text.')}</p>
      {message.attachmentIds.length > 0 && <p className="mt-1 text-xs text-muted-foreground">{message.attachmentIds.length} image attachment(s) · preview unavailable</p>}
      {Object.entries(message.reactions).length > 0 && (
        <div className="mt-2 flex flex-wrap gap-1">
          {Object.entries(message.reactions).map(([type, count]) => <span key={type} className="rounded-full bg-white px-2 py-1 text-xs">{type} · {count}</span>)}
        </div>
      )}
      <div className="mt-2 flex flex-wrap gap-1 opacity-100 md:opacity-0 md:group-hover:opacity-100 md:group-focus-within:opacity-100">
        {canReply && !message.replyToMessageId && <Button size="sm" variant="ghost" onClick={onReply}>Reply</Button>}
        {canReact && (
          <Button
            size="sm"
            variant="ghost"
            disabled={reactionPending}
            aria-pressed={liked}
            aria-busy={reactionPending}
            aria-label={reactionPending ? 'Updating reaction' : liked ? 'Unlike message' : 'Like message'}
            className={liked ? 'bg-blue-100 text-blue-700 hover:bg-blue-200' : 'text-muted-foreground'}
            onClick={onReact}
          >
            <ThumbsUp size={14} className={liked ? 'fill-current' : ''}/>
            {reactionPending ? 'Updating…' : liked ? 'Liked' : 'Like'}
          </Button>
        )}
        {own && canEdit && <Button size="sm" variant="ghost" onClick={onEdit}>Edit</Button>}
        {(own ? canDeleteOwn : canDeleteAny) && <Button size="sm" variant="ghost" onClick={onDelete}>Delete</Button>}
        {canPin && <Button size="sm" variant="ghost" onClick={onPin}><Pin size={14}/>{pinned ? 'Unpin' : 'Pin'}</Button>}
      </div>
    </article>
  )
}


