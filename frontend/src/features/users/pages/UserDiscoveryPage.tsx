import { useEffect, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Search, UsersRound } from 'lucide-react'
import { Avatar } from '@/components/ui/Avatar'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Input } from '@/components/ui/Input'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { useUserSearch } from '../hooks/useUsers'
import { FriendshipAction } from '@/features/friendships/components/FriendshipAction'
import { FollowBlockActions } from '../components/FollowBlockActions'

export function UserDiscoveryPage() {
  const [params, setParams] = useSearchParams()
  const query = (params.get('q') ?? '').trim()
  const page = Math.max(1, Number(params.get('page')) || 1)
  const [value, setValue] = useState(query)
  useEffect(() => setValue(query), [query])
  const results = useUserSearch(query, page)
  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const next = value.trim()
    setParams(next ? { q: next } : {})
  }

  return <div className="mx-auto max-w-3xl space-y-5">
    <div><p className="text-sm font-medium text-primary">Discover</p><h1 className="mt-1 text-2xl font-semibold tracking-tight">Find people</h1><p className="mt-1 text-sm text-muted-foreground">Search by username or display name.</p></div>
    <form onSubmit={submit} role="search" className="flex gap-2"><label className="relative min-w-0 flex-1"><span className="sr-only">Search people</span><Search className="absolute left-3.5 top-1/2 -translate-y-1/2 text-muted-foreground" size={18}/><Input value={value} onChange={event => setValue(event.target.value)} placeholder="Search people" className="pl-10"/></label><Button type="submit">Search</Button></form>
    {!query ? <EmptyState icon={<UsersRound/>} title="Search for people" description="Enter a username or display name to discover profiles."/> : results.isLoading ? <p className="p-8 text-center text-sm text-muted-foreground" role="status">Searching people…</p> : results.isError ? <Card><ErrorState message="People could not be loaded." onRetry={() => void results.refetch()}/></Card> : !results.data?.items.length ? <EmptyState icon={<UsersRound/>} title="No people found" description="Try a different username or display name."/> : <div className="space-y-3">{results.data.items.map(person => <Card key={person.userId} className="flex flex-wrap items-center gap-4 p-4"><Avatar src={person.avatarUrl ?? undefined} alt={person.displayName || person.username} className="size-12 bg-indigo-50"/><div className="min-w-0 flex-1"><p className="truncate font-semibold">{person.displayName?.trim() || person.username}</p><p className="text-sm text-muted-foreground">@{person.username}</p>{person.bio && <p className="mt-1 line-clamp-2 text-sm text-slate-600">{person.bio}</p>}</div><Link to={`/users/${encodeURIComponent(person.userId)}`}><Button variant="outline" size="sm">View profile</Button></Link><div className="w-full sm:w-auto"><p className="text-xs font-semibold uppercase tracking-wide text-muted-foreground">Follow and block</p><FollowBlockActions userId={person.userId}/><p className="mt-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">Friendship</p><FriendshipAction userId={person.userId}/></div></Card>)}<div className="flex items-center justify-between pt-2"><p className="text-sm text-muted-foreground">{results.data.totalCount} {results.data.totalCount === 1 ? 'person' : 'people'}</p><div className="flex gap-2"><Button variant="outline" size="sm" disabled={page <= 1} onClick={() => setParams({ q: query, page: String(page - 1) })}>Previous</Button><span className="self-center text-sm text-muted-foreground">Page {page} of {Math.max(1, results.data.totalPages)}</span><Button variant="outline" size="sm" disabled={page >= results.data.totalPages} onClick={() => setParams({ q: query, page: String(page + 1) })}>Next</Button></div></div></div>}
  </div>
}
