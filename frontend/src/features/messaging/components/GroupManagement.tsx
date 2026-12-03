import { useState } from 'react'
import { Settings2, Search, UserMinus } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Dialog } from '@/components/ui/Dialog'
import { Input } from '@/components/ui/Input'
import { useAuth } from '@/features/auth/hooks/context'
import { useUserSearch } from '@/features/users/hooks/useUsers'
import { useGroupConversation, useGroupManagement } from '../hooks/useMessaging'

export function GroupManagement({ conversationId, onLeft }: { conversationId: string; onLeft: () => void }) {
  const auth = useAuth()
  const details = useGroupConversation(conversationId)
  const actions = useGroupManagement(conversationId)
  const [open, setOpen] = useState(false)
  const [name, setName] = useState('')
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState<string[]>([])
  const people = useUserSearch(search.trim(), 1)
  const me = details.data?.members.find(member => member.userId === auth.user?.userId)
  const isOwner = me?.role === 'OWNER'
  const isManager = isOwner || me?.role === 'ADMIN'
  const busy = actions.rename.isPending || actions.addMembers.isPending || actions.removeMember.isPending || actions.leave.isPending || actions.setRole.isPending
  const error = actions.rename.isError || actions.addMembers.isError || actions.removeMember.isError || actions.leave.isError || actions.setRole.isError

  const leave = () => {
    if (!window.confirm('Leave this group? You will lose access to its messages.')) return
    void actions.leave.mutateAsync().then(onLeft).catch(() => undefined)
  }
  const remove = (userId: string, username: string) => {
    if (!window.confirm(`Remove @${username} from this group?`)) return
    void actions.removeMember.mutateAsync(userId).catch(() => undefined)
  }

  return <>
    <Button size="sm" variant="outline" className="ml-auto" onClick={() => { setName(details.data?.name ?? ''); setOpen(true) }}><Settings2 size={15}/> Group details</Button>
    <Dialog open={open} onClose={() => setOpen(false)} title="Group details">
      {details.isLoading ? <p role="status" className="text-sm text-muted-foreground">Loading group details…</p> : details.isError || !details.data ? <div><p role="alert" className="text-sm text-rose-600">Group details could not be loaded.</p><Button className="mt-3" size="sm" variant="outline" onClick={() => void details.refetch()}>Retry</Button></div> : <div className="space-y-5">
        <section><p className="text-xs text-muted-foreground">{details.data.members.length} members · Created {new Date(details.data.createdAt).toLocaleDateString()}</p>
          {isManager ? <form className="mt-3 flex gap-2" onSubmit={event => { event.preventDefault(); const value = name.trim(); if (value && value.length <= 100 && value !== details.data?.name) void actions.rename.mutateAsync(value).catch(() => undefined) }}><Input aria-label="Group name" value={name} maxLength={100} onChange={event => setName(event.target.value)}/><Button size="sm" disabled={!name.trim() || name.trim() === details.data.name || busy}>Rename</Button></form> : <p className="mt-2 font-medium">{details.data.name}</p>}
        </section>
        {isManager && <section><h3 className="text-sm font-semibold">Add members</h3><label className="relative mt-2 block"><Search className="absolute left-3 top-3 text-muted-foreground" size={16}/><Input className="pl-9" placeholder="Search people" value={search} onChange={event => setSearch(event.target.value)}/></label>
          {search.trim() && <div className="mt-2 max-h-36 overflow-y-auto rounded-lg border border-border">{people.isLoading ? <p className="p-3 text-sm">Searching…</p> : people.isError ? <p className="p-3 text-sm text-rose-600">People could not be loaded.</p> : people.data?.items.filter(person => !details.data?.members.some(member => member.userId === person.userId) && person.userId !== auth.user?.userId).map(person => <button type="button" key={person.userId} className="flex w-full items-center justify-between border-b border-border p-2 text-left text-sm last:border-0 hover:bg-slate-50" onClick={() => setSelected(current => current.includes(person.userId) ? current.filter(id => id !== person.userId) : [...current, person.userId])}>{person.displayName?.trim() || person.username}<span className="text-primary">{selected.includes(person.userId) ? 'Selected' : 'Add'}</span></button>)}</div>}
          {!!selected.length && <Button className="mt-2" size="sm" disabled={busy} onClick={() => void actions.addMembers.mutateAsync(selected).then(() => { setSelected([]); setSearch('') }).catch(() => undefined)}>Add {selected.length} member{selected.length === 1 ? '' : 's'}</Button>}
        </section>}
        <section><h3 className="mb-2 text-sm font-semibold">Members</h3><ul className="divide-y divide-border rounded-lg border border-border">{details.data.members.map(member => <li key={member.userId} className="flex flex-wrap items-center gap-2 p-3 text-sm"><span className="min-w-0 flex-1 truncate">{member.displayName?.trim() || member.username} <span className="text-muted-foreground">@{member.username}{member.userId === auth.user?.userId ? ' · You' : ''}</span></span><span className="rounded-full bg-slate-100 px-2 py-1 text-xs">{member.role.toLowerCase()}</span>
          {isOwner && member.role !== 'OWNER' && <select aria-label={`Role for ${member.username}`} className="rounded-md border border-border bg-white px-2 py-1 text-xs" value={member.role} disabled={busy} onChange={event => void actions.setRole.mutateAsync({ memberId: member.userId, role: event.target.value }).catch(() => undefined)}><option value="MEMBER">Member</option><option value="ADMIN">Admin</option></select>}
          {isManager && member.userId !== auth.user?.userId && member.role !== 'OWNER' && (isOwner || member.role === 'MEMBER') && <Button size="icon" variant="ghost" aria-label={`Remove ${member.username}`} disabled={busy} onClick={() => remove(member.userId, member.username)}><UserMinus size={16}/></Button>}
        </li>)}</ul></section>
        {error && <p role="alert" className="text-sm text-rose-600">The group change could not be completed. Check your permissions and try again.</p>}
        {me?.role !== 'OWNER' && <div className="border-t border-border pt-4"><Button variant="outline" disabled={busy} onClick={leave}>Leave group</Button></div>}
      </div>}
    </Dialog>
  </>
}
