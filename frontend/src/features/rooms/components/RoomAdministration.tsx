import { useState, type FormEvent } from 'react'
import { ArrowDown, ArrowUp, Pencil, Plus, Settings2, Trash2 } from 'lucide-react'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Dialog } from '@/components/ui/Dialog'
import { Input } from '@/components/ui/Input'
import { useRoomAdminData } from '../hooks/useRooms'
import type { Room, RoomPermissionOverride } from '../types'

const codes = ['MESSAGE_SEND', 'MESSAGE_DELETE_OWN', 'MESSAGE_DELETE_ANY']
type RoomForm = { name: string; description: string; type: string; isPublic: boolean; isAiEnabled: boolean }
const emptyForm: RoomForm = { name: '', description: '', type: 'TEXT', isPublic: true, isAiEnabled: true }

export function RoomAdministration({ communityId, rooms, permissions }: { communityId: string; rooms: Room[]; permissions: string[] }) {
  const [editing, setEditing] = useState<Room | 'new' | null>(null)
  const [form, setForm] = useState<RoomForm>(emptyForm)
  const [selected, setSelected] = useState('')
  const [userId, setUserId] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const data = useRoomAdminData(communityId, selected, permissions)
  const canCreate = permissions.includes('ROOM_CREATE')
  const canManage = permissions.includes('ROOM_MANAGE')
  const canViewMembers = permissions.includes('ROOM_MEMBER_VIEW')
  const canManageMembers = permissions.includes('ROOM_MEMBER_MANAGE')
  const saveRoom = async (event: FormEvent) => {
    event.preventDefault()
    setError('')
    try {
      if (editing === 'new') await data.create.mutateAsync({ ...form, description: form.description.trim() || null })
      else if (editing) await data.update.mutateAsync({ id: editing.id, body: { ...form, description: form.description.trim() || null, position: editing.position } })
      setEditing(null); setNotice(editing === 'new' ? 'Room created.' : 'Room updated.')
    } catch (e) { setError(ApiFailureMessage(e)) }
  }
  const openEditor = (room: Room | 'new') => { setError(''); setEditing(room); setForm(room === 'new' ? emptyForm : { name: room.name, description: room.description ?? '', type: room.type, isPublic: room.isPublic, isAiEnabled: room.isAiEnabled }) }
  const move = async (room: Room, direction: -1 | 1) => {
    const sorted = [...rooms].sort((a, b) => a.position - b.position || a.name.localeCompare(b.name))
    const i = sorted.findIndex(x => x.id === room.id), neighbor = sorted[i + direction]
    if (!neighbor) return
    setError(''); try { await data.reorder.mutateAsync([{ roomId: room.id, position: neighbor.position }, { roomId: neighbor.id, position: room.position }]) } catch (e) { setError(ApiFailureMessage(e)) }
  }
  const remove = async (room: Room) => {
    if (!window.confirm(`Delete “${room.name}”? Its messages and related room data may be deleted with it, and this cannot be undone.`)) return
    setError(''); try { await data.remove.mutateAsync(room.id); if (selected === room.id) setSelected(''); setNotice('Room deleted.') } catch (e) { setError(ApiFailureMessage(e)) }
  }
  const changeStatus = async (room: Room) => { setError(''); try { await data.status.mutateAsync({ id: room.id, status: room.status === 'ACTIVE' ? 'CLOSED' : 'ACTIVE' }); setNotice(`Room ${room.status === 'ACTIVE' ? 'closed' : 'activated'}.`) } catch (e) { setError(ApiFailureMessage(e)) } }
  const busy = data.create.isPending || data.update.isPending || data.status.isPending || data.remove.isPending || data.reorder.isPending || data.setOverrides.isPending || data.addMember.isPending || data.removeMember.isPending

  return <Card className="mt-4 p-4 sm:p-5"><div className="flex flex-wrap items-start justify-between gap-3"><div><h3 className="font-semibold">Room administration</h3><p className="mt-1 text-sm text-muted-foreground">Manage rooms separately from everyday room navigation.</p></div>{canCreate && <Button size="sm" onClick={() => openEditor('new')} disabled={busy}><Plus size={15}/>Create room</Button>}</div>
    {error && <p role="alert" className="mt-3 rounded-lg bg-red-50 p-3 text-sm text-red-700">{error}</p>}{notice && <p role="status" className="mt-3 text-sm text-emerald-700">{notice}</p>}
    {canCreate || canManage || canViewMembers || canManageMembers ? rooms.length ? <div className="mt-3 divide-y divide-border">{[...rooms].sort((a,b) => a.position-b.position || a.name.localeCompare(b.name)).map((room, i, sorted) => <div key={room.id} className="flex flex-wrap items-center gap-2 py-3"><div className="min-w-0 flex-1"><p className="truncate text-sm font-medium">{room.name}<span className="ml-2 text-xs text-muted-foreground">{room.status} · {room.isPublic ? 'Public' : 'Private'} · position {room.position}</span></p><p className="truncate text-xs text-muted-foreground">{room.description || 'No description'} · {room.type}</p></div>{canManage && <><Button size="icon" variant="ghost" aria-label={`Move ${room.name} earlier`} disabled={busy || i === 0} onClick={() => void move(room, -1)}><ArrowUp size={15}/></Button><Button size="icon" variant="ghost" aria-label={`Move ${room.name} later`} disabled={busy || i === sorted.length-1} onClick={() => void move(room, 1)}><ArrowDown size={15}/></Button><Button size="sm" variant="outline" disabled={busy} onClick={() => openEditor(room)}><Pencil size={14}/>Edit</Button><Button size="sm" variant="outline" disabled={busy} onClick={() => void changeStatus(room)}>{room.status === 'ACTIVE' ? 'Deactivate' : 'Activate'}</Button><Button size="sm" variant="outline" disabled={busy} onClick={() => setSelected(selected === room.id ? '' : room.id)}><Settings2 size={14}/>Access</Button></>}{canManage && <Button size="icon" variant="ghost" aria-label={`Delete ${room.name}`} disabled={busy} onClick={() => void remove(room)}><Trash2 size={15}/></Button>}{(canViewMembers || canManageMembers) && !room.isPublic && <Button size="sm" variant="outline" disabled={busy} onClick={() => setSelected(selected === room.id ? '' : room.id)}>Members</Button>}</div>)}</div> : <p className="mt-3 text-sm text-muted-foreground">No rooms are available to manage.</p> : null}
    {selected && <section className="mt-4 space-y-4 rounded-xl border border-border p-4"><div className="flex flex-wrap items-center justify-between gap-2"><h4 className="font-medium">Room access: {rooms.find(r => r.id === selected)?.name}</h4><Button size="sm" variant="ghost" onClick={() => setSelected('')}>Close</Button></div>
      {canManage && permissions.includes('COMMUNITY_ROLE_VIEW') && <div><p className="text-sm font-medium">Role permission overrides</p><p className="mb-2 text-xs text-muted-foreground">{rooms.find(r => r.id === selected)?.type === 'ANNOUNCEMENT' ? 'Announcement publishing requires an explicit MESSAGE_SEND allow for the role. Other overrides use community role permissions.' : 'Overrides affect sending and deleting messages for members with each role. Unset uses community role permissions.'}</p>{data.roles.isLoading || data.overrides.isLoading ? <p role="status" className="text-sm text-muted-foreground">Loading role access…</p> : data.roles.isError || data.overrides.isError ? <p role="alert" className="text-sm text-red-700">Role access could not be loaded.</p> : (data.roles.data ?? []).filter(role => role.name !== 'Owner').map(role => <RoleOverrides key={role.id} role={role} announcement={rooms.find(r => r.id === selected)?.type === 'ANNOUNCEMENT'} overrides={data.overrides.data ?? []} busy={busy} onSave={async values => { setError(''); try { await data.setOverrides.mutateAsync({ roleId: role.id, overrides: values }); setNotice(`Room permissions updated for ${role.name}.`) } catch (e) { setError(ApiFailureMessage(e)) }}} />)}</div>}
      {canManage && !permissions.includes('COMMUNITY_ROLE_VIEW') && <p className="text-sm text-muted-foreground">Room permission overrides require community role viewing access as well as room management.</p>}
      {!rooms.find(r => r.id === selected)?.isPublic && (permissions.includes('ROOM_MEMBER_VIEW') || canManageMembers) && <div><p className="text-sm font-medium">Private room members</p>{data.members.isLoading ? <p role="status" className="text-sm text-muted-foreground">Loading members…</p> : data.members.isError ? <p role="alert" className="text-sm text-red-700">Members could not be loaded.</p> : !data.members.data?.length ? <p className="mt-1 text-sm text-muted-foreground">No members have explicit room access.</p> : <ul className="mt-2 space-y-2">{data.members.data.map(member => <li key={member.userId} className="flex items-center gap-2 text-sm"><span className="min-w-0 flex-1 truncate">{member.displayName || member.username} <span className="text-xs text-muted-foreground">@{member.username}</span></span>{canManageMembers && <Button size="sm" variant="outline" disabled={busy} onClick={() => { if (window.confirm(`Remove ${member.username} from this room?`)) void data.removeMember.mutateAsync(member.userId).catch(e => setError(ApiFailureMessage(e))) }}>Remove</Button>}</li>)}</ul>}{canManageMembers && <form className="mt-3 flex flex-wrap gap-2" onSubmit={event => { event.preventDefault(); if (!userId.trim()) return; setError(''); void data.addMember.mutateAsync(userId.trim()).then(() => setUserId('')).catch(e => setError(ApiFailureMessage(e))) }}><Input aria-label="Community member user ID" value={userId} onChange={e => setUserId(e.target.value)} placeholder="Community member user ID" className="min-w-56 flex-1"/><Button size="sm" disabled={busy || !userId.trim()}>Add member</Button></form>}<p className="mt-2 text-xs text-muted-foreground">Only active members of this community can be added. Public rooms do not use explicit access grants.</p></div>}
    </section>}
    <Dialog open={Boolean(editing)} onClose={() => setEditing(null)} title={editing === 'new' ? 'Create room' : 'Edit room'}><form className="space-y-4" onSubmit={e => void saveRoom(e)}><label className="block space-y-1 text-sm">Name<Input required minLength={1} maxLength={100} value={form.name} onChange={e => setForm({ ...form, name: e.target.value })}/></label><label className="block space-y-1 text-sm">Description<Input maxLength={1000} value={form.description} onChange={e => setForm({ ...form, description: e.target.value })}/></label><label className="block space-y-1 text-sm">Type<select className="block w-full rounded-xl border border-border bg-white p-3" value={form.type} onChange={e => setForm({ ...form, type: e.target.value })}><option value="TEXT">Text</option><option value="VOICE">Voice</option><option value="ANNOUNCEMENT">Announcement</option></select></label><label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.isPublic} onChange={e => setForm({ ...form, isPublic: e.target.checked })}/>Public room (all active community members can access)</label><label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.isAiEnabled} onChange={e => setForm({ ...form, isAiEnabled: e.target.checked })}/>Bật AI Thư ký cho phòng này</label>{error && <p role="alert" className="text-sm text-red-700">{error}</p>}<div className="flex justify-end gap-2"><Button type="button" variant="outline" disabled={busy} onClick={() => setEditing(null)}>Cancel</Button><Button disabled={busy || !form.name.trim()}>{busy ? 'Saving…' : editing === 'new' ? 'Create room' : 'Save changes'}</Button></div></form></Dialog>
  </Card>
}

function RoleOverrides({ role, announcement, overrides, busy, onSave }: { role: { id: string; name: string }; announcement: boolean; overrides: RoomPermissionOverride[]; busy: boolean; onSave: (values: { code: string; isAllowed: boolean }[]) => Promise<void> }) {
  const current = overrides.filter(item => item.roleId === role.id)
  const [values, setValues] = useState<Record<string, string>>({})
  const select = (code: string) => values[code] ?? (current.find(item => item.code === code)?.isAllowed === undefined ? 'inherit' : current.find(item => item.code === code)!.isAllowed ? 'allow' : 'deny')
  return <div className="mt-2 rounded-lg bg-secondary/50 p-3"><p className="text-sm font-medium">{role.name}</p><div className="mt-2 grid gap-2 sm:grid-cols-3">{codes.map(code => <label key={code} className="text-xs">{code}<select className="mt-1 block w-full rounded-lg border border-border bg-white p-2 text-sm" value={select(code)} onChange={e => setValues({ ...values, [code]: e.target.value })}><option value="inherit">{announcement && code === 'MESSAGE_SEND' ? 'No explicit posting grant' : 'Use role default'}</option><option value="allow">{announcement && code === 'MESSAGE_SEND' ? 'Allow announcement posting' : 'Allow'}</option><option value="deny">Deny</option></select></label>)}</div><Button className="mt-2" size="sm" variant="outline" disabled={busy || !Object.keys(values).length} onClick={() => void onSave(codes.filter(code => select(code) !== 'inherit').map(code => ({ code, isAllowed: select(code) === 'allow' })))}>Save overrides</Button></div>
}
