import { apiClient } from '@/services/api/client'
import type { Community, CommunityBan, CommunityBanPage, CommunityForm, CommunityMember, CommunityMemberPage, CommunityPage, CommunityPermission, CommunityRole, CommunityRoleInput } from '../types'

export const COMMUNITY_PAGE_SIZE = 10

export const communityService = {
  browse: (search: string, page: number) => apiClient.get<CommunityPage>('/api/communities', { params: { page, pageSize: COMMUNITY_PAGE_SIZE, search: search || undefined } }).then(r => r.data),
  get: (id: string) => apiClient.get<Community>(`/api/communities/${encodeURIComponent(id)}`).then(r => r.data),
  myMembership: (id: string) => apiClient.get<CommunityMember>(`/api/communities/${encodeURIComponent(id)}/members/me`).then(r => r.data),
  join: (id: string) => apiClient.post<CommunityMember>(`/api/communities/${encodeURIComponent(id)}/members/join`).then(r => r.data),
  leave: (id: string) => apiClient.delete<void>(`/api/communities/${encodeURIComponent(id)}/members/me`).then(r => r.data),
  create: (body: CommunityForm) => apiClient.post<Community>('/api/communities', body).then(r => r.data),
  createWithMedia: (body: CommunityForm, avatar?: File, cover?: File) => {
    const data = buildCommunityFormData(body, avatar, cover)
    return apiClient.post<Community>('/api/communities/with-media', data).then(r => r.data)
  },
  update: (id: string, body: CommunityForm) => apiClient.put<Community>(`/api/communities/${encodeURIComponent(id)}`, body).then(r => r.data),
  updateWithMedia: (id: string, body: CommunityForm, avatar?: File, cover?: File) => {
    const data = buildCommunityFormData(body, avatar, cover)
    return apiClient.put<Community>(`/api/communities/${encodeURIComponent(id)}/with-media`, data).then(r => r.data)
  },
  updateStatus: (id: string, status: string) => apiClient.patch<Community>(`/api/communities/${encodeURIComponent(id)}/status`, { status }).then(r => r.data),
  delete: (id: string) => apiClient.delete<void>(`/api/communities/${encodeURIComponent(id)}`),
  members: (id: string, status: string, page: number) => apiClient.get<CommunityMemberPage>(`/api/communities/${encodeURIComponent(id)}/members`, { params: { status: status || undefined, page, pageSize: 10 } }).then(r => r.data),
  approve: (id: string, userId: string) => apiClient.post<CommunityMember>(`/api/communities/${encodeURIComponent(id)}/members/${encodeURIComponent(userId)}/approve`).then(r => r.data),
  reject: (id: string, userId: string) => apiClient.post<CommunityMember>(`/api/communities/${encodeURIComponent(id)}/members/${encodeURIComponent(userId)}/reject`).then(r => r.data),
  removeMember: (id: string, userId: string) => apiClient.delete<void>(`/api/communities/${encodeURIComponent(id)}/members/${encodeURIComponent(userId)}`),
  roles: (id: string) => apiClient.get<CommunityRole[]>(`/api/communities/${encodeURIComponent(id)}/roles`).then(r => r.data),
  permissions: () => apiClient.get<CommunityPermission[]>('/api/permissions').then(r => r.data),
  createRole: (id: string, body: CommunityRoleInput) => apiClient.post<CommunityRole>(`/api/communities/${encodeURIComponent(id)}/roles`, body).then(r => r.data),
  updateRole: (id: string, roleId: string, body: CommunityRoleInput) => apiClient.put<CommunityRole>(`/api/communities/${encodeURIComponent(id)}/roles/${encodeURIComponent(roleId)}`, body).then(r => r.data),
  deleteRole: (id: string, roleId: string, reassignToRoleId?: string) => apiClient.delete<void>(`/api/communities/${encodeURIComponent(id)}/roles/${encodeURIComponent(roleId)}`, { params: reassignToRoleId ? { reassignToRoleId } : undefined }),
  setDefaultRole: (id: string, roleId: string) => apiClient.put<CommunityRole>(`/api/communities/${encodeURIComponent(id)}/roles/${encodeURIComponent(roleId)}/default`).then(r => r.data),
  updateRolePermissions: (id: string, roleId: string, codes: string[]) => apiClient.put<CommunityRole>(`/api/communities/${encodeURIComponent(id)}/roles/${encodeURIComponent(roleId)}/permissions`, { codes }).then(r => r.data),
  assignRoles: (id: string, userId: string, roleIds: string[]) => apiClient.put<CommunityMember>(`/api/communities/${encodeURIComponent(id)}/members/${encodeURIComponent(userId)}/roles`, { roleIds }).then(r => r.data),
  ban: (id: string, userId: string) => apiClient.post<CommunityBan>(`/api/communities/${encodeURIComponent(id)}/bans/${encodeURIComponent(userId)}`, { reason: null, expiresAt: null }).then(r => r.data),
  unban: (id: string, userId: string) => apiClient.delete<void>(`/api/communities/${encodeURIComponent(id)}/bans/${encodeURIComponent(userId)}`),
  bans: (id: string, page: number) => apiClient.get<CommunityBanPage>(`/api/communities/${encodeURIComponent(id)}/bans`, { params: { page, pageSize: 10 } }).then(r => r.data),
}

function buildCommunityFormData(body: CommunityForm, avatar?: File, cover?: File) {
  const data = new FormData()
  data.append('Name', body.name)
  data.append('Description', body.description)
  data.append('IsPublic', String(body.isPublic))
  if (avatar) data.append('Avatar', avatar)
  if (cover) data.append('Cover', cover)
  return data
}
