import { useEffect, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { Search, UsersRound } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Input } from '@/components/ui/Input'
import { useAuth } from '@/features/auth/hooks/context'
import { useUserSearch } from '@/features/users/hooks/useUsers'
import { useMessagingActions } from '../hooks/useMessaging'

export function MessagesPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const [open, setOpen] = useState(searchParams.get('new') === '1')
  const [group, setGroup] = useState(false)
  const [query, setQuery] = useState('')
  const [name, setName] = useState('')
  const [selected, setSelected] = useState<string[]>([])
  const users = useUserSearch(query.trim(), 1)
  const actions = useMessagingActions()
  const auth = useAuth()
  const navigate = useNavigate()
  useEffect(() => { if (searchParams.get('new') === '1') setOpen(true) }, [searchParams])
  const close = () => { setOpen(false); setSearchParams({}, { replace: true }) }
  const startDirect = async (id: string) => {
    const result = await actions.getOrCreate.mutateAsync(id)
    close()
    navigate(`/messages/${result.conversationId}`)
  }
  const createGroup = async () => {
    const result = await actions.createGroup.mutateAsync({ name: name.trim(), memberIds: selected })
    close()
    navigate(`/messages/${result.id}`)
  }

  return <div className="flex h-full min-h-[65vh] items-center justify-center p-8 text-center">
    <div className="max-w-sm">
      <span className="mx-auto grid size-14 place-items-center rounded-2xl bg-indigo-50 text-primary"><UsersRound /></span>
      <h2 className="mt-4 text-lg font-semibold">Stay connected</h2>
      <p className="mt-1 text-sm text-muted-foreground">Choose a conversation or start a new one.</p>
      <Button className="mt-5" onClick={() => { setGroup(false); setOpen(true) }}>New message</Button>
    </div>
    {open && <div className="fixed inset-0 z-50 grid place-items-center bg-slate-950/30 p-4">
      <div className="w-full max-w-lg rounded-2xl bg-white p-5 text-left shadow-xl">
        <div className="flex items-center justify-between"><h3 className="font-semibold">{group ? 'Create a group' : 'New conversation'}</h3><button className="text-sm text-muted-foreground" onClick={close}>Close</button></div>
        <div className="mt-4 flex gap-2">{(['Person', 'Group'] as const).map((label, i) => <Button key={label} variant={group === Boolean(i) ? 'primary' : 'outline'} size="sm" onClick={() => setGroup(Boolean(i))}>{label}</Button>)}</div>
        {group && <Input className="mt-4" placeholder="Group name" value={name} onChange={e => setName(e.target.value)} maxLength={100} />}
        <label className="relative mt-4 block"><Search className="absolute left-3 top-3 text-muted-foreground" size={17} /><Input className="pl-9" placeholder="Find people by name or username" value={query} onChange={e => setQuery(e.target.value)} /></label>
        {query.trim() && <div className="mt-2 max-h-64 overflow-y-auto rounded-xl border border-border">
          {users.isLoading ? <p className="p-4 text-sm text-muted-foreground">Searching…</p> : users.isError ? <p className="p-4 text-sm text-rose-600">People could not be loaded.</p> : users.data?.items.filter(person => person.userId !== auth.user?.userId).map(person => <button key={person.userId} className="flex w-full items-center justify-between border-b border-border p-3 text-left text-sm last:border-0 hover:bg-slate-50" onClick={() => group ? setSelected(current => current.includes(person.userId) ? current.filter(id => id !== person.userId) : [...current, person.userId]) : void startDirect(person.userId)}><span>{person.displayName?.trim() || person.username} <span className="text-muted-foreground">@{person.username}</span></span>{group && <span className="text-xs text-primary">{selected.includes(person.userId) ? 'Selected' : 'Select'}</span>}</button>)}
        </div>}
        {group && <div className="mt-4 flex justify-end"><Button disabled={!name.trim() || !selected.length || actions.createGroup.isPending} onClick={() => void createGroup()}>{actions.createGroup.isPending ? 'Creating…' : `Create group${selected.length ? ` (${selected.length})` : ''}`}</Button></div>}
        {(actions.getOrCreate.isError || actions.createGroup.isError) && <p role="alert" className="mt-3 text-sm text-rose-600">The conversation could not be created. Please try again.</p>}
      </div>
    </div>}
  </div>
}
