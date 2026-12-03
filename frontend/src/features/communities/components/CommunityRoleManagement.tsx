import { useState, type FormEvent } from 'react'
import { ArrowDown, ArrowUp, Pencil, Plus, Shield, Trash2 } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Dialog } from '@/components/ui/Dialog'
import { Input } from '@/components/ui/Input'
import { ApiFailureMessage, FormAlert } from '@/features/auth/pages/form'
import { useCommunityRoleManagement } from '../hooks/useCommunities'
import type { CommunityRole } from '../types'

const OWNER_ROLE_NAME = 'Owner'

export function CommunityRoleManagement({ communityId, canManage, isOwner, actorPosition, actorPermissions }: {
  communityId: string
  canManage: boolean
  isOwner: boolean
  actorPosition: number
  actorPermissions: string[]
}) {
  const actions = useCommunityRoleManagement(communityId)
  const [editor, setEditor] = useState<CommunityRole | 'new' | null>(null)
  const [name, setName] = useState('')
  const [position, setPosition] = useState(10)
  const [deleting, setDeleting] = useState<CommunityRole | null>(null)
  const [reassignToRoleId, setReassignToRoleId] = useState('')
  const [permissionRole, setPermissionRole] = useState<CommunityRole | null>(null)
  const [selectedCodes, setSelectedCodes] = useState<string[]>([])
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const roles = actions.roles.data ?? []
  const manageable = (role: CommunityRole) => role.name !== OWNER_ROLE_NAME && (isOwner || role.position < actorPosition)
  const busy = actions.create.isPending || actions.update.isPending || actions.remove.isPending || actions.setDefault.isPending || actions.reorder.isPending || actions.updatePermissions.isPending
  const openEditor = (role: CommunityRole | 'new') => {
    setError(''); setNotice(''); setEditor(role)
    setName(role === 'new' ? '' : role.name)
    setPosition(role === 'new' ? Math.min(10, isOwner ? 100 : Math.max(0, actorPosition - 1)) : role.position)
  }
  const submitRole = async (event: FormEvent) => {
    event.preventDefault()
    if (!editor) return
    const cleanName = name.trim()
    if (!cleanName || cleanName.length > 50) { setError('Role name must contain 1 to 50 characters.'); return }
    if (!Number.isInteger(position) || position < 0 || position > 100 || (!isOwner && position >= actorPosition)) { setError(`Choose a position from 0 to ${isOwner ? 100 : Math.max(-1, actorPosition - 1)} that is below your role.`); return }
    setError('')
    try {
      if (editor === 'new') await actions.create.mutateAsync({ name: cleanName, position })
      else await actions.update.mutateAsync({ roleId: editor.id, body: { name: cleanName, position } })
      setEditor(null); setNotice(editor === 'new' ? 'Role created.' : 'Role updated.')
    } catch (failure) { setError(ApiFailureMessage(failure)) }
  }
  const confirmDelete = async () => {
    if (!deleting) return
    setError('')
    try {
      await actions.remove.mutateAsync({ roleId: deleting.id, ...(deleting.memberCount > 0 ? { reassignToRoleId } : {}) })
      setDeleting(null); setReassignToRoleId(''); setNotice('Role deleted and members reassigned where selected.')
    } catch (failure) { setError(ApiFailureMessage(failure)) }
  }
  const toggleDefault = async (role: CommunityRole) => {
    setError(''); setNotice('')
    try { await actions.setDefault.mutateAsync(role.id); setNotice(`${role.name} is now the default role.`) }
    catch (failure) { setError(ApiFailureMessage(failure)) }
  }
  const moveRole = async (role: CommunityRole, direction: -1 | 1) => {
    const sorted = [...roles].sort((a, b) => b.position - a.position)
    const index = sorted.findIndex(item => item.id === role.id)
    const neighbor = sorted[index + direction]
    if (!neighbor || !manageable(role) || !manageable(neighbor)) return
    setError(''); setNotice('')
    try { await actions.reorder.mutateAsync([{ roleId: role.id, position: neighbor.position }, { roleId: neighbor.id, position: role.position }]); setNotice('Role order updated.') }
    catch (failure) { setError(ApiFailureMessage(failure)) }
  }
  const openPermissions = (role: CommunityRole) => {
    setError(''); setNotice(''); setPermissionRole(role); setSelectedCodes(role.permissions.map(item => item.code))
  }
  const currentHasUnmanageablePermission = permissionRole?.permissions.some(item => !isOwner && !actorPermissions.includes(item.code)) ?? false
  const savePermissions = async () => {
    if (!permissionRole) return
    setError('')
    try { await actions.updatePermissions.mutateAsync({ roleId: permissionRole.id, codes: selectedCodes }); setPermissionRole(null); setNotice(`Permissions updated for ${permissionRole.name}.`) }
    catch (failure) { setError(ApiFailureMessage(failure)) }
  }

  return <Card className="p-5 sm:p-7">
    <div className="flex flex-wrap items-start justify-between gap-3"><div><h2 className="text-lg font-semibold">Roles and permissions</h2><p className="mt-1 text-sm text-muted-foreground">Manage role names, hierarchy, default membership, and permission codes.</p></div>{canManage && <Button size="sm" onClick={() => openEditor('new')} disabled={busy || (!isOwner && actorPosition <= 0)}><Plus size={16}/>Create role</Button>}</div>
    {error && <div className="mt-4"><FormAlert>{error}</FormAlert></div>}{notice && <p role="status" className="mt-3 rounded-xl bg-emerald-50 p-3 text-sm text-emerald-800">{notice}</p>}
    {actions.roles.isLoading ? <p role="status" className="py-5 text-sm text-muted-foreground">Loading roles…</p> : actions.roles.isError ? <div className="mt-4"><FormAlert>Role information could not be loaded. Refresh the page and try again.</FormAlert></div> : roles.length === 0 ? <p className="py-5 text-sm text-muted-foreground">No roles are available.</p> : <div className="mt-4 grid gap-3 sm:grid-cols-2">{[...roles].sort((a, b) => b.position - a.position).map((role, index, sorted) => {
      const isManageable = canManage && manageable(role)
      const canMoveUp = index > 0 && sorted[index - 1] && isManageable && manageable(sorted[index - 1])
      const canMoveDown = index < sorted.length - 1 && sorted[index + 1] && isManageable && manageable(sorted[index + 1])
      const cannotEditPermissions = role.permissions.some(item => !isOwner && !actorPermissions.includes(item.code))
      return <article key={role.id} className="rounded-xl border border-border p-4"><div className="flex items-start justify-between gap-2"><div className="min-w-0"><p className="font-semibold">{role.name}{role.isDefault && <span className="ml-2 rounded-full bg-primary/10 px-2 py-0.5 text-xs text-primary">Default</span>}</p><p className="mt-1 text-xs text-muted-foreground">Position {role.position} · {role.memberCount} {role.memberCount === 1 ? 'member' : 'members'}</p></div>{canManage && <div className="flex shrink-0 gap-1"><Button size="icon" variant="ghost" aria-label={`Move ${role.name} up`} title="Move up" disabled={!canMoveUp || busy} onClick={() => void moveRole(role, -1)}><ArrowUp size={15}/></Button><Button size="icon" variant="ghost" aria-label={`Move ${role.name} down`} title="Move down" disabled={!canMoveDown || busy} onClick={() => void moveRole(role, 1)}><ArrowDown size={15}/></Button></div>}</div>
        <div className="mt-3 flex flex-wrap gap-2">{isManageable && <><Button size="sm" variant="outline" disabled={busy} onClick={() => openEditor(role)}><Pencil size={14}/>Edit</Button><Button size="sm" variant="outline" disabled={busy || role.isDefault} onClick={() => { setDeleting(role); setReassignToRoleId(''); setError('') }}><Trash2 size={14}/>Delete</Button><Button size="sm" variant="outline" disabled={busy || role.isDefault} onClick={() => void toggleDefault(role)}>Set as default</Button><Button size="sm" variant="outline" disabled={busy || cannotEditPermissions || actions.permissions.isLoading || actions.permissions.isError} title={cannotEditPermissions ? 'You cannot grant every permission currently assigned to this role.' : undefined} onClick={() => openPermissions(role)}><Shield size={14}/>Permissions</Button></>}</div>
        <ul className="mt-3 flex flex-wrap gap-1.5">{role.permissions.length ? role.permissions.map(permission => <li key={permission.id} className="rounded-md bg-secondary px-2 py-1 text-xs" title={permission.description ?? undefined}>{permission.code}</li>) : <li className="text-xs text-muted-foreground">No permissions assigned.</li>}</ul>
      </article>
    })}</div>}
    {canManage && !isOwner && <p className="mt-3 text-xs text-muted-foreground">You can manage roles only below your highest role position ({actorPosition}). The Owner role is protected.</p>}

    <Dialog open={Boolean(editor)} onClose={() => setEditor(null)} title={editor === 'new' ? 'Create role' : 'Edit role'}><form onSubmit={event => void submitRole(event)} className="space-y-4"><label className="block space-y-1.5 text-sm font-medium">Role name<Input required minLength={1} maxLength={50} value={name} onChange={event => setName(event.target.value)} /></label><label className="block space-y-1.5 text-sm font-medium">Position (0–100)<Input type="number" min={0} max={100} step={1} required value={position} onChange={event => setPosition(Number(event.target.value))}/></label>{error && <FormAlert>{error}</FormAlert>}<div className="flex justify-end gap-2"><Button type="button" variant="outline" disabled={busy} onClick={() => setEditor(null)}>Cancel</Button><Button disabled={busy || !name.trim() || (!isOwner && actorPosition <= 0)}>{actions.create.isPending || actions.update.isPending ? 'Saving…' : editor === 'new' ? 'Create role' : 'Save changes'}</Button></div></form></Dialog>
    <Dialog open={Boolean(deleting)} onClose={() => setDeleting(null)} title="Delete role?"><div className="space-y-4"><p className="text-sm text-muted-foreground">Delete <strong>{deleting?.name}</strong>? This cannot be undone.{deleting?.memberCount ? ` Reassign its ${deleting.memberCount} members to another role first.` : ''}</p>{deleting && deleting.memberCount > 0 && <label className="block space-y-1.5 text-sm font-medium">Reassign members to<select required value={reassignToRoleId} onChange={event => setReassignToRoleId(event.target.value)} className="block w-full rounded-xl border border-border bg-white p-3 text-sm"><option value="">Choose a role</option>{roles.filter(role => role.id !== deleting.id && role.name !== OWNER_ROLE_NAME && manageable(role)).map(role => <option key={role.id} value={role.id}>{role.name} · {role.position}</option>)}</select></label>}{error && <FormAlert>{error}</FormAlert>}<div className="flex justify-end gap-2"><Button variant="outline" disabled={actions.remove.isPending} onClick={() => setDeleting(null)}>Cancel</Button><Button disabled={actions.remove.isPending || Boolean(deleting?.memberCount && (!reassignToRoleId || !roles.some(role => role.id === reassignToRoleId && manageable(role))))} onClick={() => void confirmDelete()}>{actions.remove.isPending ? 'Deleting…' : 'Delete role'}</Button></div></div></Dialog>
    <Dialog open={Boolean(permissionRole)} onClose={() => setPermissionRole(null)} title={`Permissions: ${permissionRole?.name ?? ''}`}><div className="space-y-4">{actions.permissions.isLoading ? <p role="status" className="text-sm text-muted-foreground">Loading permission catalog…</p> : actions.permissions.isError ? <FormAlert>Permission catalog could not be loaded.</FormAlert> : currentHasUnmanageablePermission ? <FormAlert>This role includes permissions you cannot grant. You cannot replace its full permission set without changing those permissions, so editing is unavailable.</FormAlert> : <div className="max-h-80 space-y-2 overflow-y-auto">{(actions.permissions.data ?? []).filter(item => isOwner || actorPermissions.includes(item.code)).map(permission => <label key={permission.id} className="flex items-start gap-2 rounded-lg border border-border p-2.5 text-sm"><input type="checkbox" checked={selectedCodes.includes(permission.code)} onChange={event => setSelectedCodes(current => event.target.checked ? [...current, permission.code] : current.filter(code => code !== permission.code))}/><span><span className="font-medium">{permission.code}</span>{permission.description && <span className="mt-0.5 block text-xs text-muted-foreground">{permission.description}</span>}</span></label>)}</div>}<p className="text-xs text-muted-foreground">Only permissions you currently hold are available to grant. Backend authorization remains authoritative.</p>{error && <FormAlert>{error}</FormAlert>}<div className="flex justify-end gap-2"><Button variant="outline" disabled={actions.updatePermissions.isPending} onClick={() => setPermissionRole(null)}>Cancel</Button><Button disabled={actions.updatePermissions.isPending || actions.permissions.isLoading || actions.permissions.isError || currentHasUnmanageablePermission} onClick={() => void savePermissions()}>{actions.updatePermissions.isPending ? 'Saving…' : 'Save permissions'}</Button></div></div></Dialog>
  </Card>
}
