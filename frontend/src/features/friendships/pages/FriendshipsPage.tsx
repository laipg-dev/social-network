import { useState } from 'react'
import { Link } from 'react-router-dom'
import { UsersRound } from 'lucide-react'
import { Avatar } from '@/components/ui/Avatar'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Dialog } from '@/components/ui/Dialog'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { useAuth } from '@/features/auth/hooks/context'
import { usePublicProfile } from '@/features/users/hooks/useUsers'
import { useFriendRequests, useFriends, useFriendshipMutation } from '../hooks/useFriendships'
import type { FriendRequest } from '../types'

type Section = 'incoming' | 'outgoing' | 'friends'

function PersonRequest({ request, section }: { request: FriendRequest; section: 'incoming' | 'outgoing' }) {
  const userId = section === 'incoming' ? request.senderId : request.receiverId
  const person = usePublicProfile(userId)
  const actions = useFriendshipMutation()
  const pending = Object.values(actions).some(mutation => mutation.isPending)
  if (person.isLoading) return <Card className="h-24 animate-pulse p-4" aria-label="Loading request" />
  if (person.isError || !person.data) return <Card className="flex items-center justify-between p-4"><span className="text-sm text-muted-foreground">This user profile is unavailable.</span>{section === 'incoming' ? <Button size="sm" variant="outline" disabled={pending} onClick={() => actions.reject.mutate(request.id)}>Dismiss request</Button> : <Button size="sm" variant="outline" disabled={pending} onClick={() => actions.cancel.mutate(request.id)}>Cancel request</Button>}</Card>
  const profile = person.data
  const name = profile.displayName?.trim() || profile.username
  return <Card className="flex flex-wrap items-center gap-3 p-4"><Link to={`/users/${encodeURIComponent(userId)}`} className="flex min-w-0 flex-1 items-center gap-3"><Avatar src={profile.avatarUrl ?? undefined} alt={name} className="size-12 bg-indigo-50"/><span className="min-w-0"><span className="block truncate font-semibold">{name}</span><span className="block text-sm text-muted-foreground">@{profile.username}</span></span></Link><div className="flex gap-2">{section === 'incoming' ? <><Button size="sm" disabled={pending} onClick={() => actions.accept.mutate(request.id)}>Accept</Button><Button size="sm" variant="outline" disabled={pending} onClick={() => actions.reject.mutate(request.id)}>Decline</Button></> : <Button size="sm" variant="outline" disabled={pending} onClick={() => actions.cancel.mutate(request.id)}>Cancel</Button>}</div></Card>
}

function FriendCard({ userId, onUnfriend }: { userId: string; onUnfriend: (id: string) => void }) {
  const profile = usePublicProfile(userId)
  if (profile.isLoading) return <Card className="h-24 animate-pulse p-4" aria-label="Loading friend" />
  if (profile.isError || !profile.data) return <Card className="p-4 text-sm text-muted-foreground">This friend’s profile is unavailable.</Card>
  const person = profile.data
  const name = person.displayName?.trim() || person.username
  return <Card className="flex flex-wrap items-center gap-3 p-4"><Link to={`/users/${encodeURIComponent(userId)}`} className="flex min-w-0 flex-1 items-center gap-3"><Avatar src={person.avatarUrl ?? undefined} alt={name} className="size-12 bg-indigo-50"/><span className="min-w-0"><span className="block truncate font-semibold">{name}</span><span className="block text-sm text-muted-foreground">@{person.username}</span></span></Link><Button variant="outline" size="sm" onClick={() => onUnfriend(userId)}>Unfriend</Button></Card>
}

export function FriendshipsPage() {
  const { user } = useAuth()
  const [section, setSection] = useState<Section>('incoming')
  const [page, setPage] = useState(1)
  const [removeId, setRemoveId] = useState<string | null>(null)
  const requests = useFriendRequests(section === 'outgoing' ? 'outgoing' : 'incoming', page)
  const friends = useFriends(user?.userId ?? '', page)
  const actions = useFriendshipMutation()
  const list = section === 'friends' ? friends.data : requests.data
  const isLoading = section === 'friends' ? friends.isLoading : requests.isLoading
  const isError = section === 'friends' ? friends.isError : requests.isError
  const retry = () => void (section === 'friends' ? friends.refetch() : requests.refetch())
  const changeSection = (next: Section) => { setSection(next); setPage(1) }
  return <div className="mx-auto max-w-3xl space-y-5">
    <div><p className="text-sm font-medium text-primary">Your network</p><h1 className="mt-1 text-2xl font-semibold tracking-tight">Friends</h1><p className="mt-1 text-sm text-muted-foreground">Manage requests and the people you have connected with.</p></div>
    <div role="tablist" aria-label="Friendship lists" className="flex gap-2 overflow-x-auto border-b border-border">{([['incoming', 'Incoming'], ['outgoing', 'Outgoing'], ['friends', 'Friends']] as const).map(([id, label]) => <button key={id} role="tab" aria-selected={section === id} onClick={() => changeSection(id)} className={`shrink-0 border-b-2 px-4 py-3 text-sm font-medium ${section === id ? 'border-primary text-primary' : 'border-transparent text-muted-foreground hover:text-foreground'}`}>{label}</button>)}</div>
    {isLoading ? <p className="p-8 text-center text-sm text-muted-foreground" role="status">Loading {section}…</p> : isError ? <Card><ErrorState message="Your friendship list could not be loaded." onRetry={retry}/></Card> : !list?.items.length ? <EmptyState icon={<UsersRound/>} title={section === 'incoming' ? 'No incoming requests' : section === 'outgoing' ? 'No outgoing requests' : 'No friends yet'} description={section === 'friends' ? 'Find people and send a friend request to get connected.' : 'New friend requests will appear here.'}/> : <div className="space-y-3">{section === 'friends' ? friends.data?.items.map(person => <FriendCard key={person.userId} userId={person.userId} onUnfriend={setRemoveId}/>) : requests.data?.items.map(request => <PersonRequest key={request.id} request={request} section={section}/>)}</div>}
    {!!list?.items.length && <div className="flex items-center justify-between"><p className="text-sm text-muted-foreground">{list.totalCount} total</p><div className="flex items-center gap-2"><Button size="sm" variant="outline" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</Button><span className="text-sm text-muted-foreground">Page {page} of {Math.max(1, list.totalPages)}</span><Button size="sm" variant="outline" disabled={page >= list.totalPages} onClick={() => setPage(page + 1)}>Next</Button></div></div>}
    <Dialog open={Boolean(removeId)} onClose={() => setRemoveId(null)} title="Remove friend?"><p className="text-sm text-muted-foreground">This person will be removed from your friends.</p><div className="mt-5 flex justify-end gap-2"><Button variant="outline" onClick={() => setRemoveId(null)}>Keep friend</Button><Button disabled={actions.unfriend.isPending} onClick={() => removeId && actions.unfriend.mutate(removeId, { onSuccess: () => setRemoveId(null) })}>Remove friend</Button></div></Dialog>
  </div>
}
