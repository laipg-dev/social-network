import { apiClient } from '@/services/api/client'

export interface GlobalRoleChange { id: string; actorId: string; previousRole: string; newRole: string; createdAt: string }
export interface ModerationAuditEntry { id: string; reportId: string; moderatorId: string; actionType: string; note?: string | null; previousState?: string | null; newState?: string | null; createdAt: string }

export const adminService = {
  setModerator: (userId: string, isModerator: boolean) => apiClient.put(`/api/admin/users/${encodeURIComponent(userId)}/moderator`, { isModerator }),
  roleHistory: (userId: string) => apiClient.get<GlobalRoleChange[]>(`/api/admin/users/${encodeURIComponent(userId)}/role-history`).then(response => response.data),
  moderationAudit: (page: number, pageSize: number, reportId?: string) => apiClient.get<ModerationAuditEntry[]>('/api/moderation/audit', { params: { page, pageSize, ...(reportId ? { reportId } : {}) } }).then(response => response.data),
}
