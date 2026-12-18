import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { Globe2, LockKeyhole, Search, UsersRound, Settings2 } from 'lucide-react'
import { Avatar } from '@/components/ui/Avatar'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Input } from '@/components/ui/Input'
import { Textarea } from '@/components/ui/Textarea'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { useAuth } from '@/features/auth/hooks/context'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useCommunity, useCommunityBrowse, useCommunityFormActions, useCommunityManagement, useCommunityMembership, useCommunityMembershipActions } from '../hooks/useCommunities'
import type { CommunityForm, CommunityRole } from '../types'
import { CommunityRooms } from '@/features/rooms'
import { CommunityRoleManagement } from '../components/CommunityRoleManagement'

const blank: CommunityForm = { name: '', description: '', isPublic: true, avatarUrl: '', coverUrl: '' }

export function CreateCommunityPage() {
  const navigate = useNavigate()
  const actions = useCommunityFormActions()
  const [form, setForm] = useState(blank)
  const [error, setError] = useState('')
  const submit = async (event: FormEvent) => { event.preventDefault(); setError(''); try { const community = await actions.create.mutateAsync(form); navigate(`/communities/${encodeURIComponent(community.id)}`) } catch (e) { setError(ApiFailureMessage(e)) } }
  return <div className="mx-auto max-w-2xl space-y-5"><Link to="/communities" className="text-sm text-primary">← Communities</Link><Card className="p-5 sm:p-7"><h1 className="text-2xl font-semibold">Create a community</h1><CommunityFields form={form} setForm={setForm} submit={submit} pending={actions.create.isPending} error={error} label="Create community" /></Card></div>
}

function CommunityFields({ form, setForm, submit, pending, error, label }: { form: CommunityForm; setForm: (value: CommunityForm) => void; submit: (event: FormEvent) => void; pending: boolean; error: string; label: string }) {
  const text = (key: 'name' | 'description' | 'avatarUrl' | 'coverUrl', value: string) => setForm({ ...form, [key]: value })
  return <form onSubmit={submit} className="mt-5 space-y-4"><label className="block text-sm font-medium">Name<Input required maxLength={150} value={form.name} onChange={e => text('name', e.target.value)} /></label><label className="block text-sm font-medium">Description<Textarea maxLength={2000} rows={4} value={form.description} onChange={e => text('description', e.target.value)} /></label><label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.isPublic} onChange={e => setForm({ ...form, isPublic: e.target.checked })} /> Public community</label><label className="block text-sm font-medium">Avatar URL<Input maxLength={500} value={form.avatarUrl} onChange={e => text('avatarUrl', e.target.value)} /></label><label className="block text-sm font-medium">Cover URL<Input maxLength={500} value={form.coverUrl} onChange={e => text('coverUrl', e.target.value)} /></label>{error && <p role="alert" className="text-sm text-red-600">{error}</p>}<Button disabled={pending}>{pending ? 'Saving…' : label}</Button></form>
}

export function CommunityDiscoveryPage() {
  const { user } = useAuth()
  const [params, setParams] = useSearchParams()
  const query = (params.get('q') ?? '').trim()
  const page = Math.max(1, Number(params.get('page')) || 1)
  const [value, setValue] = useState(query)
  useEffect(() => setValue(query), [query])
  const results = useCommunityBrowse(query, page)
  const submit = (event: FormEvent<HTMLFormElement>) => { event.preventDefault(); const q = value.trim(); setParams(q ? { q } : {}) }
  return <div className="mx-auto max-w-3xl space-y-5"><div className="flex items-start justify-between"><div><p className="text-sm font-medium text-primary">Discover</p><h1 className="mt-1 text-2xl font-semibold tracking-tight">Communities</h1><p className="mt-1 text-sm text-muted-foreground">Browse public and private communities.</p></div><Link to="/communities/new"><Button>Create community</Button></Link></div><form onSubmit={submit} role="search" className="flex gap-2"><label className="relative min-w-0 flex-1"><span className="sr-only">Search communities by name</span><Search className="absolute left-3.5 top-1/2 -translate-y-1/2 text-muted-foreground" size={18}/><Input value={value} onChange={e => setValue(e.target.value)} placeholder="Search communities by name" className="pl-10"/></label><Button type="submit">Search</Button></form>{results.isLoading ? <p className="p-8 text-center text-sm text-muted-foreground" role="status">Loading communities…</p> : results.isError ? <Card><ErrorState message="Communities could not be loaded." onRetry={() => void results.refetch()}/></Card> : !results.data?.items.length ? <EmptyState icon={<UsersRound/>} title="No communities found" description={query ? 'Try a different name.' : 'There are no communities to show yet.'}/> : <div className="space-y-3">{results.data.items.map(c => <CommunityDiscoveryCard key={c.id} community={c} authenticated={Boolean(user)}/>)}<div className="flex items-center justify-between pt-2"><p className="text-sm text-muted-foreground">{results.data.totalCount} {results.data.totalCount === 1 ? 'community' : 'communities'}</p><div className="flex items-center gap-2"><Button variant="outline" size="sm" disabled={page <= 1} onClick={() => setParams({ ...(query ? { q: query } : {}), page: String(page - 1) })}>Previous</Button><span className="text-sm text-muted-foreground">Page {page} of {Math.max(1, results.data.totalPages)}</span><Button variant="outline" size="sm" disabled={page >= results.data.totalPages} onClick={() => setParams({ ...(query ? { q: query } : {}), page: String(page + 1) })}>Next</Button></div></div></div>}</div>
}

function CommunityDiscoveryCard({ community, authenticated }: { community: import('../types').Community; authenticated: boolean }) {
  const actions = useCommunityMembershipActions(community.id)
  const [error, setError] = useState('')
  const pending = community.myMembershipStatus === 'PENDING'
  const active = community.myMembershipStatus === 'ACTIVE'
  const busy = actions.join.isPending
  const request = !community.isPublic
  const join = async () => {
    setError('')
    try { await actions.join.mutateAsync() } catch (e) { setError(ApiFailureMessage(e)) }
  }
  return <Card className="flex flex-wrap items-center gap-4 p-4"><Avatar src={community.avatarUrl ?? undefined} alt={community.name} className="size-12 bg-indigo-50"/><div className="min-w-0 flex-1"><p className="truncate font-semibold">{community.name}</p><p className="mt-1 line-clamp-2 text-sm text-muted-foreground">{community.description || 'No description provided.'}</p><p className="mt-2 flex items-center gap-1.5 text-xs text-muted-foreground">{community.isPublic ? <Globe2 size={13}/> : <LockKeyhole size={13}/>} {community.isPublic ? 'Public' : 'Private'} · {community.memberCount} {community.memberCount === 1 ? 'member' : 'members'}</p>{error && <p role="alert" className="mt-2 text-xs text-red-600">{error}</p>}</div><div className="flex gap-2"><Link to={`/communities/${encodeURIComponent(community.id)}`}><Button variant="outline" size="sm">View</Button></Link>{active ? <Button variant="outline" size="sm" disabled>Joined</Button> : pending ? <Button variant="outline" size="sm" disabled>Pending</Button> : authenticated ? <Button size="sm" disabled={busy || community.status !== 'ACTIVE'} onClick={() => void join}>{busy ? request ? 'Sending…' : 'Joining…' : request ? 'Request to join' : 'Join'}</Button> : <Link to="/auth/login"><Button size="sm">{request ? 'Request to join' : 'Join'}</Button></Link>}</div></Card>
}

export function CommunityDetailPage() {
  const { communityId = '' } = useParams()
  const { user } = useAuth()
  const navigate = useNavigate()
  const community = useCommunity(communityId)
  const membership = useCommunityMembership(communityId, Boolean(user))
  const actions = useCommunityMembershipActions(communityId)
  const [error, setError] = useState('')
  const [editing, setEditing] = useState(false)
  const [filter, setFilter] = useState('ACTIVE')
  const [memberPage, setMemberPage] = useState(1)
  const management = useCommunityManagement(communityId, filter, memberPage, Boolean(community.data?.myPermissions.includes('COMMUNITY_MEMBER_VIEW')), Boolean(community.data?.myPermissions.includes('COMMUNITY_ROLE_VIEW')), Boolean(community.data?.myPermissions.includes('COMMUNITY_MEMBER_MANAGE')))
  const formActions = useCommunityFormActions(communityId)
  const [form, setForm] = useState<CommunityForm>(blank)
  useEffect(() => { if (community.data) setForm({ name: community.data.name, description: community.data.description ?? '', isPublic: community.data.isPublic, avatarUrl: community.data.avatarUrl ?? '', coverUrl: community.data.coverUrl ?? '' }) }, [community.data])
  const status = community.data?.myMembershipStatus ?? membership.data?.status ?? null
  const run = async (action: 'join' | 'leave') => { setError(''); try { if (action === 'join') await actions.join.mutateAsync(); else await actions.leave.mutateAsync() } catch (e) { setError(ApiFailureMessage(e)) } }
  if (community.isLoading) return <p className="p-8 text-center text-sm text-muted-foreground" role="status">Loading community…</p>
  if (community.isError || !community.data) return <div className="mx-auto max-w-3xl"><Card><ErrorState message="This community could not be loaded. It may be private or unavailable to your account." onRetry={() => void community.refetch()}/></Card></div>
  const c = community.data
  const has = (permission: string) => c.myPermissions.includes(permission)
  const canEdit = has('COMMUNITY_EDIT'), canDelete = has('COMMUNITY_DELETE'), canViewMembers = has('COMMUNITY_MEMBER_VIEW'), canManageMembers = has('COMMUNITY_MEMBER_MANAGE'), canViewRoles = has('COMMUNITY_ROLE_VIEW'), canManageRoles = has('COMMUNITY_ROLE_MANAGE')
  const runManage = async (fn: () => Promise<unknown>) => { setError(''); try { await fn(); await community.refetch() } catch (e) { setError(ApiFailureMessage(e)) } }
  const busy = actions.join.isPending || actions.leave.isPending
  return <div className="mx-auto max-w-3xl space-y-5"><Link to="/communities" className="text-sm text-primary">← Discover communities</Link><Card className="overflow-hidden"><div className="h-40 bg-gradient-to-br from-indigo-100 to-sky-100">{c.coverUrl && <img src={c.coverUrl} alt="" className="size-full object-cover"/>}</div><div className="p-5 sm:p-7"><div className="flex flex-wrap items-start gap-4"><Avatar src={c.avatarUrl ?? undefined} alt={c.name} className="-mt-12 size-20 border-4 border-white bg-indigo-50 text-xl"/><div className="min-w-0 flex-1 pt-1"><h1 className="text-2xl font-semibold">{c.name}</h1><p className="mt-1 flex items-center gap-1.5 text-sm text-muted-foreground">{c.isPublic ? <Globe2 size={14}/> : <LockKeyhole size={14}/>} {c.isPublic ? 'Public community' : 'Private community'} · {c.memberCount} {c.memberCount === 1 ? 'member' : 'members'}</p></div>{canEdit && <Button variant="outline" onClick={() => setEditing(!editing)}><Settings2 size={16}/> Manage</Button>}{status === 'ACTIVE' ? <Button variant="outline" disabled={busy || c.ownerId === user?.userId} onClick={() => void run('leave')}>{c.ownerId === user?.userId ? 'Owner' : busy ? 'Leaving…' : 'Leave community'}</Button> : status === 'PENDING' ? <Button variant="outline" disabled>Request pending</Button> : <Button disabled={busy || !user || c.status !== 'ACTIVE'} onClick={() => void run('join')}>{busy ? c.isPublic ? 'Joining…' : 'Sending request…' : c.isPublic ? 'Join community' : 'Request to join'}</Button>}</div><p className="mt-5 whitespace-pre-wrap text-sm leading-6 text-slate-700">{c.description || 'No description provided.'}</p><div className="mt-6 border-t border-border pt-4 text-sm text-muted-foreground"><p>Created by <Link className="font-medium text-primary" to={`/users/${encodeURIComponent(c.ownerId)}`}>{c.ownerDisplayName?.trim() || c.ownerUsername}</Link></p></div>{error && <p role="alert" className="mt-4 text-sm text-red-600">{error}</p>}{membership.isError && status == null && <p className="mt-3 text-xs text-muted-foreground">Membership details are not available.</p>}</div></Card>
    {status === 'ACTIVE' && <CommunityRooms communityId={communityId} permissions={c.myPermissions} />}
    {editing && <Card className="p-5 sm:p-7"><h2 className="text-lg font-semibold">Community settings</h2><CommunityFields form={form} setForm={setForm} pending={formActions.update.isPending} error={error} label="Save changes" submit={event => { event.preventDefault(); void runManage(async () => { await formActions.update.mutateAsync(form); setEditing(false) }) }}/><div className="mt-4 flex flex-wrap gap-2"><Button variant="outline" onClick={() => { const next = c.status === 'ACTIVE' ? 'CLOSED' : 'ACTIVE'; if (window.confirm(`Set community status to ${next}?`)) void runManage(() => formActions.status.mutateAsync(next)) }}>{c.status === 'ACTIVE' ? 'Close community' : 'Reopen community'}</Button>{canDelete && <Button variant="outline" onClick={() => { if (window.confirm('Delete this community permanently?')) void runManage(async () => { await formActions.remove.mutateAsync(); navigate('/communities') }) }}>Delete community</Button>}</div></Card>}
    {canManageRoles && !canViewRoles && <Card className="p-5"><p className="text-sm text-muted-foreground">You can manage roles, but role viewing permission is required to load the roles for editing.</p></Card>}
    {canViewRoles && <CommunityRoleManagement communityId={communityId} canManage={canManageRoles} isOwner={c.ownerId === user?.userId} actorPermissions={c.myPermissions}/>}
        {canViewMembers && <Card className="p-5 sm:p-7">
      <h2 className="text-lg font-semibold">Members and requests</h2>
      <div className="mt-3 flex flex-wrap gap-2">{['ACTIVE', 'PENDING', 'LEFT', 'REJECTED'].map(s => <Button key={s} size="sm" variant={filter === s ? 'primary' : 'outline'} onClick={() => { setFilter(s); setMemberPage(1) }}>{s === 'ACTIVE' ? 'Members' : s === 'PENDING' ? 'Join requests' : s[0] + s.slice(1).toLowerCase()}</Button>)}</div>
      {management.members.isLoading ? <p role="status" className="p-5 text-sm text-muted-foreground">Loading members…</p> : management.members.isError ? <ErrorState message="Members could not be loaded." onRetry={() => void management.members.refetch()}/> : !management.members.data?.items.length ? <p className="p-5 text-sm text-muted-foreground">No {filter.toLowerCase()} members found.</p> : <div className="mt-3 divide-y divide-border">{management.members.data.items.map(m => <div key={m.userId} className="flex flex-wrap items-center gap-3 py-3"><Avatar src={m.avatarUrl ?? undefined} alt={m.displayName ?? m.username} className="size-10"/><div className="min-w-0 flex-1"><p className="font-medium">{m.displayName || m.username}</p><p className="text-xs text-muted-foreground">@{m.username} · {m.roles.map(r => r.name).join(', ') || 'No role'} · {m.status}</p></div>{canManageMembers && m.status === 'PENDING' && <><Button size="sm" disabled={management.approve.isPending} onClick={() => void runManage(() => management.approve.mutateAsync(m.userId))}>Approve</Button><Button size="sm" variant="outline" onClick={() => { if (window.confirm(`Reject ${m.username}'s request?`)) void runManage(() => management.reject.mutateAsync(m.userId)) }}>Reject</Button></>}{canManageMembers && m.status === 'ACTIVE' && m.userId !== c.ownerId && <><Button size="sm" variant="outline" onClick={() => { if (window.confirm(`Remove ${m.username} from this community?`)) void runManage(() => management.remove.mutateAsync(m.userId)) }}>Remove</Button><Button size="sm" variant="outline" onClick={() => { if (window.confirm(`Ban ${m.username} from this community?`)) void runManage(() => management.ban.mutateAsync(m.userId)) }}>Ban</Button></>}{canManageRoles && canViewRoles && m.status === 'ACTIVE' && m.userId !== c.ownerId && <RoleAssignment initial={m.roles.map(r => r.id)} roles={management.roles.data ?? []} busy={management.assign.isPending} onSave={roleIds => void runManage(() => management.assign.mutateAsync({ userId: m.userId, roleIds }))}/>}</div>)}</div>}
      {management.members.data && <div className="mt-3 flex items-center justify-between"><span className="text-xs text-muted-foreground">{management.members.data.totalCount} results</span><div className="flex gap-2"><Button size="sm" variant="outline" disabled={memberPage <= 1} onClick={() => setMemberPage(memberPage - 1)}>Previous</Button><Button size="sm" variant="outline" disabled={memberPage >= management.members.data.totalPages} onClick={() => setMemberPage(memberPage + 1)}>Next</Button></div></div>}
      {canManageMembers && <section className="mt-5 border-t border-border pt-4"><h3 className="font-medium">Banned members</h3>{management.bans.isLoading ? <p className="py-3 text-sm text-muted-foreground">Loading bans…</p> : management.bans.isError ? <ErrorState message="Banned members could not be loaded." onRetry={() => void management.bans.refetch()}/> : management.bans.data?.items.length ? management.bans.data.items.map(ban => <div key={ban.id} className="flex items-center gap-3 border-b border-border py-3"><span className="min-w-0 flex-1 text-sm">{ban.displayName || ban.username}{ban.reason ? ` · ${ban.reason}` : ''}</span><Button size="sm" variant="outline" disabled={management.unban.isPending} onClick={() => { if (window.confirm(`Unban ${ban.username}?`)) void runManage(() => management.unban.mutateAsync(ban.userId)) }}>Unban</Button></div>) : <p className="py-3 text-sm text-muted-foreground">No banned members.</p>}</section>}
    </Card>}
  </div>
}

function RoleAssignment({ initial, roles, busy, onSave }: { initial: string[]; roles: CommunityRole[]; busy: boolean; onSave: (ids: string[]) => void }) {
  const [selected, setSelected] = useState(initial)
  const initialKey = initial.join(',')
  useEffect(() => setSelected(initialKey ? initialKey.split(',') : []), [initialKey])
  const assignable = roles.filter(role => role.name !== 'Owner')
  return <div className="flex flex-wrap items-center gap-2"><select aria-label="Assign member roles" multiple value={selected} disabled={busy} onChange={e => setSelected(Array.from(e.target.selectedOptions, option => option.value))} className="max-w-40 rounded-lg border border-border p-2 text-xs">{assignable.map(role => <option key={role.id} value={role.id}>{role.name}</option>)}</select><Button size="sm" variant="outline" disabled={busy} onClick={() => onSave(selected)}>Save roles</Button></div>
}


