import { useState, type FormEvent } from 'react'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Dialog } from '@/components/ui/Dialog'
import { Input } from '@/components/ui/Input'
import { ApiFailureMessage, FormAlert } from '@/features/auth/pages/form'
import { useCommunityRoleManagement } from '../hooks/useCommunities'
import type { CommunityPermission, CommunityRole } from '../types'
import { togglePermissionSelection, validatePermissionSelection } from '../utils/permissionSelection'

const OWNER_ROLE_NAME = 'Owner'

export function CommunityRoleManagement({ communityId, canManage, isOwner, actorPermissions }: {
  communityId: string
  canManage: boolean
  isOwner: boolean
  actorPermissions: string[]
}) {
  const actions = useCommunityRoleManagement(communityId)
  const [editor, setEditor] = useState<CommunityRole | 'new' | null>(null)
  const [name, setName] = useState('')
  const [selectedCodes, setSelectedCodes] = useState<string[]>([])
  const [deleting, setDeleting] = useState<CommunityRole | null>(null)
  const [reassignToRoleId, setReassignToRoleId] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const roles = actions.roles.data ?? []
  const permissionCatalog = actions.permissions.data ?? []
  const busy = actions.create.isPending || actions.update.isPending || actions.remove.isPending || actions.setDefault.isPending
  const canEditPermissions = editor === 'new'
    || (editor !== null && editor.permissions.every(item => isOwner || actorPermissions.includes(item.code)))
  const selectedPermissionErrors = editor !== null && canEditPermissions && !actions.permissions.isLoading && !actions.permissions.isError
    ? validatePermissionSelection(selectedCodes, permissionCatalog)
    : []

  const openEditor = (role: CommunityRole | 'new') => {
    setError('')
    setNotice('')
    setEditor(role)
    setName(role === 'new' ? '' : role.name)
    setSelectedCodes(role === 'new' ? [] : role.permissions.map(item => item.code))
  }

  const submitRole = async (event: FormEvent) => {
    event.preventDefault()
    if (!editor) return
    const cleanName = name.trim()
    if (!cleanName || cleanName.length > 50) {
      setError('Role name must contain 1 to 50 characters.')
      return
    }

    if (canEditPermissions) {
      if (actions.permissions.isLoading || actions.permissions.isError) {
        setError('The permission catalog must be available before saving this permission set.')
        return
      }
      const selectionErrors = validatePermissionSelection(selectedCodes, permissionCatalog)
      if (selectionErrors.length) {
        setError(selectionErrors.join(' '))
        return
      }
    }

    setError('')
    try {
      if (editor === 'new') {
        await actions.create.mutateAsync({ name: cleanName, permissionCodes: selectedCodes })
      } else {
        await actions.update.mutateAsync({
          roleId: editor.id,
          body: canEditPermissions
            ? { name: cleanName, permissionCodes: selectedCodes }
            : { name: cleanName },
        })
      }
      setEditor(null)
      setNotice(editor === 'new' ? 'Role created.' : 'Role updated.')
    } catch (failure) {
      setError(ApiFailureMessage(failure))
    }
  }

  const confirmDelete = async () => {
    if (!deleting) return
    setError('')
    try {
      await actions.remove.mutateAsync({ roleId: deleting.id, ...(deleting.memberCount > 0 ? { reassignToRoleId } : {}) })
      setDeleting(null)
      setReassignToRoleId('')
      setNotice('Role deleted and members reassigned where selected.')
    } catch (failure) {
      setError(ApiFailureMessage(failure))
    }
  }

  const toggleDefault = async (role: CommunityRole) => {
    setError('')
    setNotice('')
    try {
      await actions.setDefault.mutateAsync(role.id)
      setNotice(`${role.name} is now the default role.`)
    } catch (failure) {
      setError(ApiFailureMessage(failure))
    }
  }

  const manageable = (role: CommunityRole) => role.name !== OWNER_ROLE_NAME
  const onPermissionToggle = (permission: CommunityPermission, checked: boolean) => {
    const result = togglePermissionSelection(selectedCodes, permission.code, checked, permissionCatalog)
    const unavailableRequiredPermissions = result.codes.filter(code =>
      !isOwner && !actorPermissions.includes(code) && !selectedCodes.includes(code),
    )
    if (unavailableRequiredPermissions.length) {
      setError(`You cannot grant required permission(s): ${unavailableRequiredPermissions.join(', ')}.`)
      setNotice('')
      return
    }
    setError(result.error)
    setNotice(result.message)
    if (!result.error) setSelectedCodes(result.codes)
  }
  const permissionGroups = permissionCatalog.reduce<Record<string, CommunityPermission[]>>((groups, permission) => {
    const category = permission.category || 'Other'
    groups[category] ??= []
    groups[category].push(permission)
    return groups
  }, {})
  const selectedPermissions = selectedCodes.map(code =>
    permissionCatalog.find(permission => permission.code === code)
    ?? (editor !== 'new' && editor ? editor.permissions.find(permission => permission.code === code) : undefined)
    ?? {
      id: code,
      code,
      description: null,
      category: 'Other',
      requiredPermissionCodes: [],
      conflictingPermissionCodes: [],
      includedPermissionCodes: [],
      includedByPermissionCodes: [],
      overlappingPermissionCodes: [],
      isEnforced: false,
    },
  )
  const selectedInclusions = selectedPermissions.flatMap(permission =>
    permission.includedPermissionCodes
      .filter(code => selectedCodes.includes(code))
      .map(code => `${code} is already included by ${permission.code}.`),
  )

  return <Card className="p-5 sm:p-7">
    <div className="flex flex-wrap items-start justify-between gap-3"><div><h2 className="text-lg font-semibold">Roles and permissions</h2><p className="mt-1 text-sm text-muted-foreground">Manage role names, default membership, and permissions.</p></div>{canManage && <Button size="sm" onClick={() => openEditor('new')} disabled={busy || actions.permissions.isLoading || actions.permissions.isError}><Plus size={16}/>Create role</Button>}</div>
    {error && <div className="mt-4"><FormAlert>{error}</FormAlert></div>}{notice && <p role="status" className="mt-3 rounded-xl bg-emerald-50 p-3 text-sm text-emerald-800">{notice}</p>}
    {actions.roles.isLoading ? <p role="status" className="py-5 text-sm text-muted-foreground">Loading roles…</p> : actions.roles.isError ? <div className="mt-4"><FormAlert>Role information could not be loaded. Refresh the page and try again.</FormAlert></div> : roles.length === 0 ? <p className="py-5 text-sm text-muted-foreground">No roles are available.</p> : <div className="mt-4 grid gap-3 sm:grid-cols-2">{[...roles].sort((a, b) => a.name.localeCompare(b.name)).map(role => {
      const isManageable = canManage && manageable(role)
      return <article key={role.id} className="rounded-xl border border-border p-4"><div className="flex items-start justify-between gap-2"><div className="min-w-0"><p className="font-semibold">{role.name}{role.isDefault && <span className="ml-2 rounded-full bg-primary/10 px-2 py-0.5 text-xs text-primary">Default</span>}</p><p className="mt-1 text-xs text-muted-foreground">{role.memberCount} {role.memberCount === 1 ? 'member' : 'members'}</p></div></div>
        <div className="mt-3 flex flex-wrap gap-2">{isManageable && <><Button size="sm" variant="outline" disabled={busy || actions.permissions.isLoading || actions.permissions.isError} onClick={() => openEditor(role)}><Pencil size={14}/>Edit</Button><Button size="sm" variant="outline" disabled={busy || role.isDefault} onClick={() => { setDeleting(role); setReassignToRoleId(''); setError('') }}><Trash2 size={14}/>Delete</Button><Button size="sm" variant="outline" disabled={busy || role.isDefault} onClick={() => void toggleDefault(role)}>Set as default</Button></>}</div>
        <ul className="mt-3 flex flex-wrap gap-1.5">{role.permissions.length ? role.permissions.map(permission => <li key={permission.id} className="rounded-md bg-secondary px-2 py-1 text-xs" title={permission.description ?? undefined}>{permission.code}</li>) : <li className="text-xs text-muted-foreground">No permissions assigned.</li>}</ul>
      </article>
    })}</div>}
    <Dialog open={Boolean(editor)} onClose={() => setEditor(null)} title={editor === 'new' ? 'Create role' : 'Edit role'}><form onSubmit={event => void submitRole(event)} className="space-y-4">
      <label className="block space-y-1.5 text-sm font-medium">Role name<Input required minLength={1} maxLength={50} value={name} onChange={event => setName(event.target.value)} /></label>
      {actions.permissions.isLoading ? <p role="status" className="text-sm text-muted-foreground">Loading permission catalog…</p> : actions.permissions.isError ? <FormAlert>Permission catalog could not be loaded. Permission sets cannot be changed.</FormAlert> : <>
        {editor !== 'new' && !canEditPermissions && <FormAlert>You have permissions on this role that you cannot grant. Its permission set is shown but locked; you can still update the role name.</FormAlert>}
        <section aria-label="Selected permissions" className="space-y-2">
          <div className="flex items-center justify-between"><h3 className="text-sm font-semibold">Selected permissions</h3><span className="text-xs text-muted-foreground">{selectedCodes.length} selected</span></div>
          {selectedPermissions.length ? <ul className="flex max-h-24 flex-wrap gap-1.5 overflow-y-auto">{selectedPermissions.map(permission => <li key={permission.code} className="rounded-md bg-primary/10 px-2 py-1 text-xs text-primary">{permission.code}</li>)}</ul> : <p className="text-xs text-muted-foreground">No permissions selected.</p>}
          {selectedPermissionErrors.map(message => <p key={message} role="alert" className="text-xs text-destructive">{message}</p>)}
          {selectedInclusions.map(message => <p key={message} className="text-xs text-muted-foreground">{message} Selecting both is allowed but does not broaden access.</p>)}
        </section>
        <div className="max-h-72 space-y-4 overflow-y-auto pr-1">
          {Object.entries(permissionGroups).sort(([a], [b]) => a.localeCompare(b)).map(([category, permissions]) => <section key={category} aria-label={`${category} permissions`} className="space-y-2">
            <h3 className="text-sm font-semibold">{category}</h3>
            {permissions.sort((a, b) => a.code.localeCompare(b.code)).map(permission => {
              const checked = selectedCodes.includes(permission.code)
              const canGrant = isOwner || actorPermissions.includes(permission.code)
              return <label key={permission.id} className="flex items-start gap-2 rounded-lg border border-border p-2.5 text-sm">
                <input type="checkbox" checked={checked} disabled={!canEditPermissions || !canGrant} onChange={event => onPermissionToggle(permission, event.target.checked)}/>
                <span><span className="font-medium">{permission.code}</span>{permission.description && <span className="mt-0.5 block text-xs text-muted-foreground">{permission.description}</span>}
                  {permission.requiredPermissionCodes.length > 0 && <span className="mt-0.5 block text-xs text-muted-foreground">Requires: {permission.requiredPermissionCodes.join(', ')}</span>}
                  {permission.conflictingPermissionCodes.length > 0 && <span className="mt-0.5 block text-xs text-muted-foreground">Conflicts with: {permission.conflictingPermissionCodes.join(', ')}</span>}
                  {permission.includedPermissionCodes.length > 0 && <span className="mt-0.5 block text-xs text-muted-foreground">Also grants: {permission.includedPermissionCodes.join(', ')}</span>}
                  {permission.includedByPermissionCodes.length > 0 && <span className="mt-0.5 block text-xs text-muted-foreground">Included by: {permission.includedByPermissionCodes.join(', ')}</span>}
                  {permission.overlappingPermissionCodes.length > 0 && <span className="mt-0.5 block text-xs text-muted-foreground">Overlaps in some capabilities with: {permission.overlappingPermissionCodes.join(', ')}</span>}
                  {!permission.isEnforced && <span className="mt-0.5 block text-xs text-amber-700">No current backend authorization check uses this permission.</span>}
                  {!canGrant && <span className="mt-0.5 block text-xs text-muted-foreground">You do not hold this permission.</span>}
                </span>
              </label>
            })}
          </section>)}
        </div>
        <p className="text-xs text-muted-foreground">Review the selected permissions before saving. Required permissions are selected automatically; conflicting permissions cannot be combined. Backend validation remains authoritative.</p>
      </>}
      {error && <FormAlert>{error}</FormAlert>}
      <div className="flex justify-end gap-2"><Button type="button" variant="outline" disabled={busy} onClick={() => setEditor(null)}>Cancel</Button><Button disabled={busy || !name.trim() || (canEditPermissions && (actions.permissions.isLoading || actions.permissions.isError || selectedPermissionErrors.length > 0))}>{actions.create.isPending || actions.update.isPending ? 'Saving…' : editor === 'new' ? 'Create role' : 'Save changes'}</Button></div>
    </form></Dialog>
    <Dialog open={Boolean(deleting)} onClose={() => setDeleting(null)} title="Delete role?"><div className="space-y-4"><p className="text-sm text-muted-foreground">Delete <strong>{deleting?.name}</strong>? This cannot be undone.{deleting?.memberCount ? ` Reassign its ${deleting.memberCount} members to another role first.` : ''}</p>{deleting && deleting.memberCount > 0 && <label className="block space-y-1.5 text-sm font-medium">Reassign members to<select required value={reassignToRoleId} onChange={event => setReassignToRoleId(event.target.value)} className="block w-full rounded-xl border border-border bg-white p-3 text-sm"><option value="">Choose a role</option>{roles.filter(role => role.id !== deleting.id && role.name !== OWNER_ROLE_NAME).map(role => <option key={role.id} value={role.id}>{role.name}</option>)}</select></label>}{error && <FormAlert>{error}</FormAlert>}<div className="flex justify-end gap-2"><Button variant="outline" disabled={actions.remove.isPending} onClick={() => setDeleting(null)}>Cancel</Button><Button disabled={actions.remove.isPending || Boolean(deleting?.memberCount && (!reassignToRoleId || !roles.some(role => role.id === reassignToRoleId && role.name !== OWNER_ROLE_NAME)))} onClick={() => void confirmDelete()}>{actions.remove.isPending ? 'Deleting…' : 'Delete role'}</Button></div></div></Dialog>
  </Card>
}
