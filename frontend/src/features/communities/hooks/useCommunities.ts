import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { communityService } from '../services/communityService'

export const communityKeys = {
  all: ['communities'] as const,
  browse: (search: string, page: number) => [...communityKeys.all, 'browse', search, page] as const,
  detail: (id: string) => [...communityKeys.all, 'detail', id] as const,
  membership: (id: string) => [...communityKeys.all, 'membership', id] as const,
  members: (id: string, status: string, page: number) => [...communityKeys.all, 'members', id, status, page] as const,
  roles: (id: string) => [...communityKeys.all, 'roles', id] as const,
}

export function useCommunityManagement(id: string, status = 'ACTIVE', page = 1, enabled = true, rolesEnabled = enabled, bansEnabled = enabled) {
  const client = useQueryClient()
  const members = useQuery({ queryKey: communityKeys.members(id, status, page), queryFn: () => communityService.members(id, status, page), enabled: Boolean(id) && enabled })
  const roles = useQuery({ queryKey: communityKeys.roles(id), queryFn: () => communityService.roles(id), enabled: Boolean(id) && rolesEnabled })
  const bans = useQuery({ queryKey: [...communityKeys.all, 'bans', id], queryFn: () => communityService.bans(id, 1), enabled: Boolean(id) && bansEnabled })
  const refresh = async () => Promise.all([client.invalidateQueries({ queryKey: communityKeys.all }), client.invalidateQueries({ queryKey: communityKeys.detail(id) }), client.invalidateQueries({ queryKey: [...communityKeys.all, 'members', id] }), client.invalidateQueries({ queryKey: communityKeys.roles(id) })])
  return { members, roles, bans,
    approve: useMutation({ mutationFn: (userId: string) => communityService.approve(id, userId), onSuccess: refresh }),
    reject: useMutation({ mutationFn: (userId: string) => communityService.reject(id, userId), onSuccess: refresh }),
    remove: useMutation({ mutationFn: (userId: string) => communityService.removeMember(id, userId), onSuccess: refresh }),
    assign: useMutation({ mutationFn: ({ userId, roleIds }: { userId: string; roleIds: string[] }) => communityService.assignRoles(id, userId, roleIds), onSuccess: refresh }),
    ban: useMutation({ mutationFn: (userId: string) => communityService.ban(id, userId), onSuccess: refresh }),
    unban: useMutation({ mutationFn: (userId: string) => communityService.unban(id, userId), onSuccess: refresh }),
  }
}

export function useCommunityRoleManagement(id: string) {
  const client = useQueryClient()
  const roles = useQuery({ queryKey: communityKeys.roles(id), queryFn: () => communityService.roles(id), enabled: Boolean(id) })
  const permissions = useQuery({ queryKey: ['permissions', 'catalog'], queryFn: communityService.permissions })
  const refresh = async () => Promise.all([
    client.invalidateQueries({ queryKey: communityKeys.roles(id) }),
    client.invalidateQueries({ queryKey: [...communityKeys.all, 'members', id] }),
    client.invalidateQueries({ queryKey: communityKeys.detail(id) }),
  ])
  return {
    roles,
    permissions,
    create: useMutation({ mutationFn: (body: import('../types').CommunityRoleInput) => communityService.createRole(id, body), onSuccess: refresh }),
    update: useMutation({ mutationFn: ({ roleId, body }: { roleId: string; body: import('../types').CommunityRoleInput }) => communityService.updateRole(id, roleId, body), onSuccess: refresh }),
    remove: useMutation({ mutationFn: ({ roleId, reassignToRoleId }: { roleId: string; reassignToRoleId?: string }) => communityService.deleteRole(id, roleId, reassignToRoleId), onSuccess: refresh }),
    setDefault: useMutation({ mutationFn: (roleId: string) => communityService.setDefaultRole(id, roleId), onSuccess: refresh }),
    reorder: useMutation({ mutationFn: (items: import('../types').CommunityRolePositionItem[]) => communityService.reorderRoles(id, items), onSuccess: refresh }),
    updatePermissions: useMutation({ mutationFn: ({ roleId, codes }: { roleId: string; codes: string[] }) => communityService.updateRolePermissions(id, roleId, codes), onSuccess: refresh }),
  }
}

export function useCommunityFormActions(id?: string) {
  const client = useQueryClient()
  const invalidate = async (community: { id: string }) => { await Promise.all([client.invalidateQueries({ queryKey: communityKeys.all }), client.invalidateQueries({ queryKey: communityKeys.detail(community.id) })]) }
  return {
    create: useMutation({ mutationFn: (body: import('../types').CommunityForm) => communityService.create(body), onSuccess: invalidate }),
    update: useMutation({ mutationFn: (body: import('../types').CommunityForm) => communityService.update(id!, body), onSuccess: invalidate }),
    status: useMutation({ mutationFn: (status: string) => communityService.updateStatus(id!, status), onSuccess: invalidate }),
    remove: useMutation({ mutationFn: () => communityService.delete(id!), onSuccess: async () => { await client.invalidateQueries({ queryKey: communityKeys.all }); client.removeQueries({ queryKey: communityKeys.detail(id!) }) } }),
  }
}

export function useCommunityBrowse(search: string, page: number) {
  return useQuery({ queryKey: communityKeys.browse(search, page), queryFn: () => communityService.browse(search, page) })
}

export function useCommunity(id: string) {
  return useQuery({ queryKey: communityKeys.detail(id), queryFn: () => communityService.get(id), enabled: Boolean(id) })
}

export function useCommunityMembership(id: string, enabled: boolean) {
  return useQuery({ queryKey: communityKeys.membership(id), queryFn: () => communityService.myMembership(id), enabled: Boolean(id) && enabled, retry: false })
}

export function useCommunityMembershipActions(id: string) {
  const client = useQueryClient()
  const refresh = async () => Promise.all([
    client.invalidateQueries({ queryKey: communityKeys.all }),
    client.invalidateQueries({ queryKey: communityKeys.detail(id) }),
    client.invalidateQueries({ queryKey: communityKeys.membership(id) }),
  ])
  return {
    join: useMutation({ mutationFn: () => communityService.join(id), onSuccess: async membership => { client.setQueryData(communityKeys.membership(id), membership); await refresh() } }),
    leave: useMutation({ mutationFn: () => communityService.leave(id), onSuccess: async () => { client.removeQueries({ queryKey: communityKeys.membership(id) }); await refresh() } }),
  }
}
