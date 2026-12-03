import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Avatar } from '@/components/ui/Avatar'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { useBlockedUsers, useFollowers, useFollowing, useSocialGraphActions } from '../hooks/useSocialGraph'
import { ApiFailureMessage } from '@/features/auth/pages/form'

function PeopleList({ title, query, blocked = false, onPageChange }: { title: string; query: ReturnType<typeof useFollowers> | ReturnType<typeof useBlockedUsers>; blocked?: boolean; onPageChange: (page: number) => void }) {
  const [error, setError] = useState('')
  const actions = useSocialGraphActions()
  if (query.isLoading) return <p role="status" className="p-8 text-center text-sm text-muted-foreground">Loading {title.toLowerCase()}…</p>
  if (query.isError || !query.data) return <Card><ErrorState message={`${title} could not be loaded.`} onRetry={() => void query.refetch()}/></Card>
  const data = query.data
  return <section className="mx-auto max-w-3xl space-y-4"><h1 className="text-2xl font-semibold">{title}</h1>{error && <p role="alert" className="text-sm text-rose-700">{error}</p>}{!data.items.length ? <EmptyState title={blocked ? 'No blocked people' : `No ${title.toLowerCase()} yet`} description={blocked ? 'People you block will appear here.' : 'There are no people to show on this page.'}/> : <div className="space-y-3">{data.items.map(person => <Card key={person.userId} className="flex flex-wrap items-center gap-3 p-4"><Avatar src={person.avatarUrl ?? undefined} alt={person.displayName || person.username} className="size-11"/><div className="min-w-0 flex-1"><p className="font-semibold">{person.displayName?.trim() || person.username}</p><p className="text-sm text-muted-foreground">@{person.username}</p></div><Link to={`/users/${encodeURIComponent(person.userId)}`} className="text-sm text-primary">View profile</Link>{blocked && <Button size="sm" variant="outline" disabled={actions.unblock.isPending} onClick={() => { setError(''); actions.unblock.mutate(person.userId, { onError: e => setError(ApiFailureMessage(e)) }) }}>Unblock</Button>}</Card>)}</div>}<div className="flex items-center justify-between"><span className="text-sm text-muted-foreground">{data.totalCount} people · Page {data.page}</span><div className="flex gap-2"><Button variant="outline" size="sm" disabled={data.page <= 1} onClick={() => onPageChange(data.page - 1)}>Previous</Button><Button variant="outline" size="sm" disabled={data.page * data.pageSize >= data.totalCount} onClick={() => onPageChange(data.page + 1)}>Next</Button></div></div></section>
}

export function UserFollowersPage() { const { userId = '' } = useParams(); const [page, setPage] = useState(1); const query = useFollowers(userId, page); return <PeopleList title="Followers" query={query} onPageChange={setPage}/> }
export function UserFollowingPage() { const { userId = '' } = useParams(); const [page, setPage] = useState(1); const query = useFollowing(userId, page); return <PeopleList title="Following" query={query} onPageChange={setPage}/> }
export function BlockedUsersPage() { const [page, setPage] = useState(1); const query = useBlockedUsers(page); return <><div className="mb-4"><Link to="/profile" className="text-sm text-primary">Back to profile</Link></div><PeopleList title="Blocked people" query={query} blocked onPageChange={setPage}/></> }
